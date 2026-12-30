import json, unittest, tempfile, zipfile
from pathlib import Path
import import_chatgpt, prepare_archive

class ArchiveTests(unittest.TestCase):
    def test_import(self):
        with tempfile.TemporaryDirectory() as folder:
            root=Path(folder)
            incoming=root/'incoming'
            ident='8ded0f34-826a-4043-8836-06d394f8f56f'
            (root/'chatgpt-inventory.json').write_text(json.dumps([dict(id=ident,index=12,project='test')]))
            def node(id,parent,role,text):
                return dict(id=id,parent=parent,message=dict(author=dict(role=role),content=dict(content_type='text',parts=[text])))
            data={'id':ident,'mapping':{
                'a':node('a',None,'system','unwanted content'),
                'b':node('b','a','user','What is the adopted project color?'),
                'c':node('c','b','assistant','Teal is the approved project color.'),
                'd':node('d','b','assistant','An alternate response.'),
                'e':node('e','c','assistant','unwanted reasoning')},'current_node':'e'}
            data['mapping']['e']['message']['channel']='analysis'
            with zipfile.ZipFile(root/'test.zip','w') as z:
                z.writestr('conversations-001.json',json.dumps([data]))
                z.writestr('user.json','unwanted account data')
            import_chatgpt.main(root,root/'test.zip')
            record=json.loads((incoming/'gpt-0012.json').read_bytes())
            self.assertEqual(record['project'],'test')
            self.assertEqual([m["role"] for m in record['messages']],['user','assistant'])
            self.assertEqual(len(record['alternateMessages']),1)
            self.assertNotIn("unwanted",(root/'conversations.jsonl').read_text())
            self.assertEqual(len((root/'training-candidates.jsonl').read_bytes().splitlines()),1)
            self.assertEqual(json.loads((root/'summary.json').read_bytes())['pendingChatGPT'],0)

    def test_exclusions(self):
        for example in ('Contact me at example@example.com','[[private]] My private contact','This is a password: not-a-real-example'):
            msgs=[dict(role="user",text=example),dict(role="assistant",text="A sufficiently long example response.")]
            self.assertFalse(list(prepare_archive.pair_candidates(msgs)))
        for key in ['truncated','imageCount']:
            msgs=[dict(role="user",text="Which color was chosen?"),dict(role="assistant",text="A sufficiently long example response.")]
            msgs[0][key]=1
            self.assertFalse(list(prepare_archive.pair_candidates(msgs)))
if __name__=='__main__':unittest.main()
