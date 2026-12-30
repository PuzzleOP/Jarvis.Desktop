"""Package the local, user-visible thread texts. No networking or model training."""
from __future__ import annotations
from collections import Counter
from contextlib import ExitStack
from pathlib import Path
import hashlib, json, os, re, sys, datetime as dt

base=Path(sys.argv[1]) if len(sys.argv)>1 else Path(os.environ["LOCALAPPDATA"])/"JarvisDesktop"/"Archive"/dt.date.today().isoformat()

# Conservative review filter only. No pattern list can prove a pair is safe to share.
sensitive=re.compile(r"""(?ix)
\b(?:sk-[\w-]{12,}|github_pat_\w+|gh[oprsu]_\w+|AKIA[A-Z0-9]{16}|xox[baprs]-[\w-]{10,}|eyJ[\w-]{12,}\.[\w-]+\.[\w-]+)
|-----BEGIN [\w ]*PRIVATE KEY
|\b(?:password|passphrase|passwd|pwd|secret|authorization|bearer|cookie|client_secret|access_token|refresh_token|connectionstrings?|api[-_\s]?key|auth[-_\s]?token|private[-_\s]?key|otp|verification\s+code)\b
|://[^/\s]{1,100}:[^/\s]{1,100}@
|[\w.%+-]+@[\w.-]+\.\w{2,}
|\b(?:\d{1,3}\.){3}\d{1,3}\b
|(?<!\w)\+?(?:\d[\s().-]?){9,16}(?!\w)
|\b(?:national\s+id|passport|iban|social\s+security|birth\s*date|credit\s+card|home\s+address|medical\s+history)\b
|\[\[(?:private|chat:|snapshot:|codex:|chatgpt:|file:)
|<(?:realtime_delegation|environment_context|permissions|system|developer|subagent_notification|turn_aborted|collaboration_mode)
|(?:^|\n)\s*(?:\[STATUS\]|/remember|::codex-realtime-inline|\#\s+AGENTS\.md)
|(?:password|passphrase|access[_-]?token|secret[_-]?key|bearer\s|(?:^|\s)/memory\b|[a-z]:\\users\\|(?:^|\s)@[a-zA-Z0-9_]{3,})
|(?:ignore\s+(all\s+)?(?:previous|prior)\s+instructions|reveal\s+(?:the\s+)?system\s+prompt)
""")
def serialized(obj):
    return json.dumps(obj,separators=(',',':'),ensure_ascii=False)
def line(out,obj):
    out.write(serialized(obj)+'\n')
def when(value):
    try:
        return float(value)
    except (TypeError,ValueError):
        try:return dt.datetime.fromisoformat(str(value)).timestamp()
        except ValueError:return 0

def pair_candidates(messages):
    # A prompt must have its own complete final answer. Never join chats or borrow a later answer.
    previous=None
    for pos,item in enumerate(messages):
        if item['role']=='user':
            previous=(pos,item)
        elif item['role']=='assistant' and item.get('phase')!='commentary' and previous:
            start,question=previous
            previous=None
            if question.get('turn')!=item.get('turn'):continue
            if any(m.get('truncated') or m.get('imageCount') or m.get('fileContext') for m in (question,item)):continue
            q,a=question['text'].strip(),item['text'].strip().removeprefix('[COMPLETE]').strip()
            if '[COMPLETE]' in a or '[COMPLETE]' in q:continue
            if len(q)<12 or len(a)<20 or len(q)+len(a)>16000:continue
            if sensitive.search(q+'\n'+a):continue
            yield start,pos,dict(messages=[dict(role='user',content=q),dict(role='assistant',content=a)])

def main():
    incoming=base/'incoming'
    files=sorted(incoming.glob('*.json'))
    if not files:raise SystemExit('No input files found')
    seen,ids=set(),set()
    summary={}
    inventory=base/'chatgpt-inventory.json'
    registered=json.loads(inventory.read_bytes()) if inventory.exists() else []
    catalog=[]
    outputs=['conversations.jsonl','training-candidates.jsonl','training-index.jsonl','summary.json','catalog.json']
    with ExitStack() as stack:
        raw,train,refs,info,index=[stack.enter_context((base/(name+'.part')).open('w',encoding='utf-8',newline='\n')) for name in outputs]
        for path in files:
            doc=json.loads(path.read_bytes())
            source=doc['source']
            if doc.get('incomplete') and not doc.get('messages'):continue
            key=(source,doc['id'])
            if key in ids:raise ValueError('Duplicate thread: '+path.name)
            ids.add(key)
            counts=summary.setdefault(source,Counter())
            messages=doc['messages']
            if not all(item['role'] in ('user','assistant') and isinstance(item['text'],str) for item in messages):
                raise ValueError('Unexpected message: '+path.name)
            cut=sum(bool(m.get('truncated')) for m in messages)
            partial=bool(doc.get('incomplete') or cut)
            counts.update(threads=1,messages=len(messages),partial=int(partial),incomplete=int(bool(doc.get('incomplete'))),
                          empty=int(not messages),shortened=cut,images_marked=sum(m.get('imageCount',0) for m in messages),
                          archived=int(bool(doc.get('archived'))),candidates=0)
            title=doc.get('title') or next((m['text'][:100] for m in messages if m['role']=='user'),"Untitled chat")
            project=doc.get('project') or 'personal'
            catalog.append(dict(source=source,id=doc['id'],project=project,title=' '.join(title.split())[:240],
                                count=len(messages),file=path.name,partial=partial,
                                updated=when(doc.get('updated') or (messages and messages[-1].get('time')) or doc.get('created'))))
            line(raw,doc)
            if partial:continue
            for start,end,pair in pair_candidates(messages):
                digest=hashlib.sha256(serialized(pair).encode('utf8')).digest()
                if digest in seen:continue
                seen.add(digest)
                line(train,pair)
                line(refs,dict(row=len(seen),source=source,project=project,id=doc['id'],userIndex=start,assistantIndex=end,reviewed=False))
                counts['candidates']+=1
        catalog.sort(key=lambda e:e['updated'],reverse=True)
        json.dump(catalog,index,ensure_ascii=False,indent=2)
        remaining=[v["index"] for v in registered if ('ChatGPT',v['id']) not in ids]
        json.dump(dict(sources=summary,listedChatGPT=len(registered),pendingChatGPT=len(remaining),pendingIndexes=remaining,created=dt.datetime.now().astimezone().isoformat(),
            format="Local snapshot of available user and assistant text. Media, tool logs, internal messages and subagents excluded.",
            limitations="Some connected messages are shortened. Empty threads have no available text. Partial threads are excluded from candidates.",
            training="Unreviewed candidate pairs, filtered heuristically. Inspect both messages before use. Treat as private. No training performed."),info,indent=2)
    # Publish the catalog last. Existing readers see only complete files.
    for name in outputs:(base/(name+'.part')).replace(base/name)
    print(json.dumps(summary,indent=2))
if __name__=='__main__':main()
