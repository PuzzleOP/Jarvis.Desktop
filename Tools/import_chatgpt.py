"""Merge a user-selected ChatGPT export with a Jarvis text archive, retaining existing IDs."""
from pathlib import Path
import json, re, sys, os, zipfile, tempfile, uuid
import prepare_archive

def conversations(src):
    if src.suffix.lower()=='.zip':
        with zipfile.ZipFile(src) as z:
            items=[i for i in z.infolist() if re.fullmatch(r'conversations(?:[-_]\d+)?\.json',Path(i.filename).name,re.I)]
            if not items:raise ValueError('No conversations JSON in ZIP')
            for entry in items:
                with z.open(entry) as handle:
                    yield from parse(handle)
    else:
        with src.open('rb') as handle:yield from parse(handle)

def parse(handle):
    items=json.load(handle)
    if isinstance(items,dict):items=items.get('conversations')
    if not isinstance(items,list):raise ValueError('Expected a ChatGPT conversation list')
    yield from items

def extract(node):
    msg=node.get('message') or {}
    role=(msg.get('author') or {}).get('role')
    info=msg.get('metadata') or {}
    if role not in ('user','assistant') or info.get('is_visually_hidden_from_conversation') or info.get('is_user_system_message'):return
    if msg.get('recipient') not in ('all',None) or msg.get('channel') not in (None,'final'):return
    body=msg.get('content') or {}
    if body.get('content_type') not in ('text','multimodal_text'):return
    parts=body.get('parts') or []
    text='\n'.join(p for p in parts if isinstance(p,str))
    images=sum(isinstance(p,dict) and p.get('content_type')=='image_asset_pointer' for p in parts)
    if not text.strip() and not images:return
    item=dict(role=role,text=text,time=msg.get('create_time'),node=node.get('id'),parent=node.get('parent'))
    if images:item['imageCount']=images
    if msg.get('status') not in ('finished_successfully',None):item['truncated']=True
    return item

def transform(chat,old):
    mapping=chat.get('mapping') or {}
    ident=str(uuid.UUID(chat.get('conversation_id') or chat['id']))
    node=chat.get('current_node')
    if not node and mapping:node=max(mapping,key=lambda k:(mapping[k].get('message') or {}).get('create_time') or 0)
    path=set();selected=[]
    while node:
        if node in path or node not in mapping:raise ValueError('Invalid conversation path')
        path.add(node)
        item=extract(mapping[node])
        if item:selected.append(item)
        node=mapping[node].get('parent')
    selected.reverse()
    alternate=[item for k,v in mapping.items() if k not in path and (item:=extract(v))]
    return dict(source='ChatGPT',id=ident,project=old.get('project') or chat.get('gizmo_id') or 'personal',
                title=chat.get('title') or old.get('title') or 'Untitled chat',created=chat.get('create_time'),
                updated=chat.get('update_time'),archived=bool(chat.get('is_archived',old.get('archived'))),
                messages=selected,alternateMessages=alternate,origin='user export',truncated=sum(1 for m in selected if m.get('truncated')))

def main(base,src):
    dest=base/'incoming'
    dest.mkdir(parents=True,exist_ok=True)
    inventory=base/'chatgpt-inventory.json'
    registered=json.loads(inventory.read_bytes()) if inventory.exists() else []
    known={v['id']:(f"gpt-{v['index']:04}.json",v) for v in registered}
    for f in dest.glob('gpt-*.json'):
        existing=json.loads(f.read_bytes())
        known[existing['id']]=(f.name,existing)
    counts={'merged':0,'kept':0,'alternate_messages':0}
    with tempfile.TemporaryDirectory(dir=base) as stage:
        for chat in conversations(src):
            ident=str(uuid.UUID(chat.get('conversation_id') or chat['id']))
            filename,old=known.get(ident,('gpt-'+ident+'.json',{}))
            doc=transform(chat,old)
            if old.get('messages') and (not doc['messages'] or (
                prepare_archive.when(old.get('updated'))>prepare_archive.when(doc.get('updated')) and
                len(old['messages'])>len(doc['messages']))):
                counts['kept']+=1
                continue
            counts['merged']+=1
            counts['alternate_messages']+=len(doc['alternateMessages'])
            (Path(stage)/filename).write_text(json.dumps(doc,ensure_ascii=True),encoding='utf8')
        if not sum(counts.values()):raise ValueError("Empty export")
        for f in Path(stage).glob('gpt-*.json'):
            target=dest/f.name
            if target.exists():
                backup=base/'before-import'
                backup.mkdir(exist_ok=True)
                copy=backup/f.name
                if not copy.exists():copy.write_bytes(target.read_bytes())
            f.replace(target)
    prepare_archive.base=base
    prepare_archive.main()
    print(json.dumps(counts))

if __name__=='__main__':
    main(Path(sys.argv[1]),Path(sys.argv[2]))
