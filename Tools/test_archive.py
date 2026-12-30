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

    def pair(self):
        return [dict(role='user',text='Where is the short note stored?',turn=1),
                dict(role='assistant',text='It is in the selected project folder.',turn=1)]

    def test_no_automatic_training_from_files(self):
        pair=self.pair()
        pair[0]['fileContext']=True
        self.assertFalse(list(prepare_archive.pair_candidates(pair)))
        pair=self.pair()
        pair[0]['text']='[[file:guide.txt]] Summarize'
        self.assertFalse(list(prepare_archive.pair_candidates(pair)))

    def test_no_cross_turn_answers(self):
        pair=self.pair()
        pair[1]['turn']=2
        self.assertFalse(list(prepare_archive.pair_candidates(pair)))

    def test_skip_progress_messages(self):
        pair=self.pair()
        pair.insert(1,dict(role='assistant',text='Intermediate status update before the final.',phase='commentary',turn=1))
        rows=list(prepare_archive.pair_candidates(pair))
        self.assertEqual(len(rows),1)
        self.assertEqual(rows[0][1],2)

    def test_no_hidden_messages(self):
        for role in ('system','developer','tool'):
            self.assertIsNone(import_chatgpt.extract(dict(message=dict(author=dict(role=role),content=dict(content_type='text',parts=['test'])))))
        for attrs in [dict(channel='analysis'),dict(metadata=dict(is_visually_hidden_from_conversation=True)),dict(recipient='tool')]:
            self.assertIsNone(import_chatgpt.extract(dict(message=dict(author=dict(role='assistant'),content=dict(content_type='text',parts=['test']),**attrs))))

    def test_zip_does_not_extract_external_files(self):
        with tempfile.TemporaryDirectory() as folder:
            root=Path(folder)
            with zipfile.ZipFile(root/'input.zip','w') as z:
                z.writestr('../unrelated.txt','never extract')
                z.writestr('conversations.json','[]')
            self.assertEqual(list(import_chatgpt.conversations(root/'input.zip')),[])
            self.assertEqual(list(root.iterdir()),[root/'input.zip'])

    def test_corrupt_parent_cycle_fails(self):
        with self.assertRaises(ValueError):
            import_chatgpt.transform(dict(id='00000000-0000-0000-0000-000000000001',mapping={'a':dict(parent='a')},current_node='a'),{})

    def test_partials_excluded_and_duplicates_removed(self):
        with tempfile.TemporaryDirectory() as folder:
            root=Path(folder)
            incoming=root/'incoming'
            incoming.mkdir()
            for n in range(3):
                messages=self.pair()
                if n==2:messages[0]['truncated']=True
                (incoming/f'desktop-{n}.json').write_text(json.dumps(dict(id=str(n),source='Jarvis',messages=messages)))
            previous=prepare_archive.base
            try:
                prepare_archive.base=root
                prepare_archive.main()
            finally:prepare_archive.base=previous
            self.assertEqual(len((root/'training-candidates.jsonl').read_bytes().splitlines()),1)
            self.assertEqual(len((root/'conversations.jsonl').read_bytes().splitlines()),3)
            self.assertEqual(json.loads((root/'summary.json').read_bytes())['sources']['Jarvis']['shortened'],1)
if __name__=='__main__':unittest.main()
