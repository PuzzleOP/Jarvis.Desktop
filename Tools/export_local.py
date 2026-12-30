"""Create a local text snapshot. Reads only user-visible messages, not instructions, reasoning or tools."""
from __future__ import annotations
import collections, contextlib, datetime, io, json, os, re, sqlite3, sys, zipfile
from pathlib import Path
from compression import zstd

APP = Path(os.environ["LOCALAPPDATA"]) / "JarvisDesktop"
HOME = Path(os.environ.get("CODEX_HOME", Path.home()/".codex"))
DEST = Path(sys.argv[1]) if len(sys.argv)>1 else APP/"Archive"/datetime.date.today().isoformat()
DEST.mkdir(parents=True,exist_ok=True)
OUT=DEST/"incoming"
OUT.mkdir(exist_ok=True)
stats=collections.Counter()
def write(name,obj):
    temp=OUT/(name+".part")
    temp.write_text(json.dumps(obj,ensure_ascii=True,separators=(',',':')),encoding='utf8')
    temp.replace(OUT/(name+'.json'))

def main_files():
    for root in [HOME/'sessions', HOME/'archived_sessions']:
        for f in root.rglob('rollout-*'):
            if f.is_file() and f.suffix in ('.zst','.jsonl'):
                yield f, None,root.name=='archived_sessions'
        for f in root.glob('*.zip'):
            with zipfile.ZipFile(f) as z:
                for i in z.infolist():
                    if i.filename.endswith(('.zst','.jsonl')) and Path(i.filename).name.startswith('rollout-'):
                        yield f,i.filename,root.name=='archived_sessions'

@contextlib.contextmanager
def read(f,entry):
    with contextlib.ExitStack() as stack:
        if entry:
            z=stack.enter_context(zipfile.ZipFile(f))
            raw=stack.enter_context(z.open(entry))
        else:
            raw=stack.enter_context(f.open("rb"))
        fp=stack.enter_context(zstd.open(raw,"rb")) if str(entry or f).endswith(".zst") else raw
        yield fp

def clean_voice(value):
    if '<realtime_delegation>' in value and '<input>' in value:
        body=re.search(r'<input>(.*?)</input>',value,re.S)
        if body:return body[1].strip()
    if value.startswith('<send_user_message_question_reply>'):
        try:
            ans=json.loads(value.split('>',1)[1].split('</send_user_message_question_reply>')[0])
            return '\n'.join(q["question"]+' '+q["answer"] for q in ans)
        except (ValueError,KeyError,TypeError):pass
    return value

def main():
    names={}
    index=HOME/'session_index.jsonl'
    if index.exists():
        for row in index.read_bytes().splitlines():
            try:
                data=json.loads(row)
                if data.get("id"):names[data["id"]]=data.get("thread_name")
            except ValueError:pass
    sources=collections.defaultdict(list)
    for f,entry,archived in main_files():
        try:
            with read(f,entry) as fp:
                meta=json.loads(fp.readline())["payload"]
                if isinstance(meta.get("source"),dict) and "subagent" in meta['source']:continue
                sources[meta['id']].append((f,entry,archived))
        except Exception as ex:stats["meta_"+type(ex).__name__]+=1
    print(len(sources),"primary Codex threads",flush=True)
    for i,(ident,inputs) in enumerate(sources.items()):
        msgs=[]; seen=set(); header=None; gaps=0
        main_inputs=[v for v in inputs if not v[1]]
        # ZIP entries can be old snapshots of a conversation that later grew.
        selected=main_inputs or inputs
        for f,entry,archived in selected:
            try:
                with read(f,entry) as fp:
                    meta=json.loads(fp.readline())['payload']
                    if header is None:header=meta
                    for line in fp:
                        if b'"event_msg"' not in line[:180]:continue
                        if not any(t in line[:1000] for t in (b'"UserMessage"',b'"AgentMessage"',b'"user_message"',b'"agent_message"')):continue
                        try:d=json.loads(line)
                        except ValueError:gaps+=1;continue
                        if d.get('type')!='event_msg':continue
                        p=d.get('payload',{})
                        if p.get('type')=='item_completed':
                            item=p.get('item',{})
                            if item.get('type') not in ['UserMessage','AgentMessage']:continue
                            user=item['type']=='UserMessage'
                            parts=item.get('content',[])
                            txt='\n'.join(a.get('text','') for a in parts if a.get('type') in ('text','Text'))
                            imgs=sum(a.get('type') in ('image','local_image','Image','LocalImage') for a in parts)
                        elif p.get('type') in ['user_message','agent_message']:
                            item=p;user=p['type']=='user_message';txt=p.get('message','');imgs=0
                        else:continue
                        if user:txt=clean_voice(txt)
                        if not txt.strip() and not imgs:continue
                        stamp=d.get('timestamp','')
                        key=item.get('id') or (stamp,user,txt)
                        if key in seen:continue
                        seen.add(key)
                        message=dict(time=stamp,role="user" if user else "assistant",text=txt)
                        if not user:message["phase"]=item.get('phase') or 'final_answer'
                        if imgs:message['imageCount']=imgs
                        msgs.append(message)
            except Exception as ex:
                stats["body_"+type(ex).__name__]+=1;gaps+=1
        if not header:continue
        msgs.sort(key=lambda x:x['time'])
        title=names.get(ident) or next((m['text'].strip().split('\n')[0][:110] for m in msgs if m['role']=='user' and m['text'].strip()),"Codex chat")
        obj=dict(source='Codex',id=ident,project=header.get('cwd') or 'general',created=header.get('timestamp'),title=title,
                 archived=any(v[2] for v in inputs),messages=msgs)
        if gaps:obj['incomplete']='read errors'
        write('codex-'+ident,obj)
        stats['codex']+=1;stats['codex_messages']+=len(msgs)
        if i%10==0:print(dict(stats),flush=True)
    dbpath=APP/'history.db'
    if dbpath.exists():
        with contextlib.closing(sqlite3.connect(dbpath.as_uri()+'?mode=ro',uri=True)) as db:
            for ident,title in db.execute('SELECT id,title FROM chats ORDER BY id'):
                msgs=[]
                for tid,model,prompt,answer,img,detail in db.execute('SELECT id,model,prompt,answer,image IS NOT NULL,stats FROM turns WHERE chat=? ORDER BY id',(ident,)):
                    msgs.extend([dict(role='user',text=prompt,turn=tid,imageCount=int(img),fileContext='\nFiles  ·  ' in detail),dict(role='assistant',model=model,text=answer,turn=tid)])
                write('desktop-'+str(ident),dict(source="Jarvis",project="desktop",id=str(ident),title=title,messages=msgs))
                stats['jarvis']+=1;stats['jarvis_messages']+=len(msgs)
            examples=[dict(messages=[dict(role='user',content=p),dict(role='assistant',content=a)]) for p,a in db.execute('SELECT prompt,answer FROM examples ORDER BY id')]
            (DEST/'reviewed.jsonl').write_text(''.join(json.dumps(x,ensure_ascii=False)+'\n' for x in examples),encoding='utf8')
            stats["reviewed"]=len(examples)
    print(dict(stats),flush=True)
    (DEST/'local-status.json').write_text(json.dumps(stats,indent=2))
if __name__=='__main__':main()
