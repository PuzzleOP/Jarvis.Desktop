using Jarvis.Core;

namespace Jarvis.Tests;

public class ConversationTests : LocalFixture
{
    [Theory]
    [InlineData(false,false)]
    [InlineData(false,true)]
    [InlineData(true,false)]
    [InlineData(true,true)]
    public void ProjectPermissionRoundTripsAcrossChats(bool create,bool automatic)
    {
        long one,two;
        FolderAccess project;
        using(var first=Open())
        {
            project=first.SaveProject("Editor",Access with {Create=create,Automatic=automatic});
            one=first.Append(null,LocalModel.Coder,"One","a",null,"",project);
            two=first.Append(null,LocalModel.Vision,"Two","b",null,"",project);
            first.Append(one,LocalModel.Coder,"Next","c",null,"");
        }
        using var db=Open();
        Assert.Equal(project,db.ChatFolder(one));
        Assert.Equal(project,db.ChatFolder(two));
        db.SetChatFolder(one,null);
        Assert.Null(db.ChatFolder(one));
        Assert.Equal(project,db.ChatFolder(two));
        db.ForgetProject(project.ProjectId!.Value);
        Assert.Null(db.ChatFolder(two));
        Assert.Equal(2,db.History(one).Count);
        Assert.Single(db.History(two));
    }

    [Fact]
    public void PendingPreviewDraftTransfersExactlyOnce()
    {
        var original=new RestartDraft(null,"Unsent message",[12,44,86],LocalModel.Vision,true,Access);
        using(var first=Open())first.SaveForRestart(original);
        using(var replacement=Open())
        {
            var restored=Assert.IsType<RestartDraft>(replacement.TakeForRestart());
            Assert.Equal(original.Text,restored.Text);
            Assert.Equal(original.Attachment,restored.Attachment);
            Assert.Equal(original.PendingFolder,restored.PendingFolder);
            Assert.Equal(original.Model,restored.Model);
            Assert.True(restored.MaxGpu);
            Assert.Null(replacement.TakeForRestart());
            Assert.Empty(replacement.Conversations());
            Assert.Empty(replacement.Examples());
        }
    }

    [Fact]
    public void EmptyWindowCannotReplaceAnotherDraft()
    {
        using var db=Open();
        db.SaveForRestart(new(null,"Draft",null,LocalModel.Coder,false,null));
        db.SaveForRestart(new(null,"",null,LocalModel.Vision,false,null));
        Assert.Equal("Draft",db.TakeForRestart()?.Text);
        Assert.Null(db.TakeForRestart());
    }

    [Fact]
    public void TwoPopulatedWindowsKeepBothDrafts()
    {
        using var db=Open();
        db.SaveForRestart(new(null,"First",null,LocalModel.Coder,false,null));
        db.SaveForRestart(new(null,"Second",null,LocalModel.Coder,false,null));
        Assert.Equal("Second",db.TakeForRestart()?.Text);
        Assert.Equal("First",db.TakeForRestart()?.Text);
        Assert.Null(db.TakeForRestart());
    }

    [Fact]
    public void RejectProjectNameCollisionWithoutReplacingFolder()
    {
        using var db=Open();
        var saved=db.SaveProject("Build",Access);
        Assert.Throws<ArgumentException>(()=>db.SaveProject(" build ",Access with {Create=false}));
        Assert.Equal(saved,Assert.Single(db.Projects()));
    }
    [Fact]
    public void LegacyChatHasNoImplicitGrant()
    {
        var path=Path.Combine(Root,"test.db");
        using(var old=new Microsoft.Data.Sqlite.SqliteConnection("Data Source="+path+";Pooling=False"))
        {
            old.Open();
            using var cmd=old.CreateCommand();
            cmd.CommandText="""
                CREATE TABLE chats(id INTEGER PRIMARY KEY AUTOINCREMENT,title TEXT NOT NULL);
                INSERT INTO chats(title) VALUES('Before update');
                CREATE TABLE personal_memory(id INTEGER PRIMARY KEY,display_name TEXT NOT NULL,facts TEXT NOT NULL,preferences TEXT NOT NULL);
                INSERT INTO personal_memory VALUES(1,'Robin','Example profile','Short');
                """;
            cmd.ExecuteNonQuery();
        }
        using var db=Open();
        Assert.Equal("Robin",db.ReadMemory().Name);
        Assert.Empty(db.Projects());
        Assert.Null(db.ChatFolder(1));
        db.SetChatFolder(1,Access);
        Assert.Equal(Access,db.ChatFolder(1));
    }
    [Fact]
    public void DeletingChatDoesNotDeleteProjectOrFiles()
    {
        using var db=Open();
        var grant=db.SaveProject("Example",Access);
        long id=db.Append(null,LocalModel.Coder,"One","reply",null,"",grant);
        File.WriteAllText(Path.Combine(Root,"keep.txt"),"keep");
        db.DeleteChat(id);
        Assert.Null(db.ChatFolder(id));
        Assert.Single(db.Projects());
        Assert.Equal("keep",ProjectFiles.Read(grant,"keep.txt"));
    }
    [Fact]
    public void FailedRebindRollsBackInsteadOfLosingOldAccess()
    {
        using var db=Open();
        long id=db.Append(null,LocalModel.Coder,"One","reply",null,"",Access);
        Assert.Throws<Microsoft.Data.Sqlite.SqliteException>(()=>db.SetChatFolder(id,Access with {ProjectId=9999}));
        Assert.Equal(Access,db.ChatFolder(id));
    }
    [Fact]
    public void BrokenLinkDoesNotCreateAnEmptyConversation()
    {
        using var db=Open();
        Assert.Throws<Microsoft.Data.Sqlite.SqliteException>(()=>db.Append(null,LocalModel.Coder,"A","B",null,"",Access with {ProjectId=99}));
        Assert.Empty(db.Conversations());
        Assert.Equal(1,db.Append(null,LocalModel.Coder,"Fresh","Ok",null,""));
    }
    [Theory]
    [InlineData("[[chat:999]]")]
    [InlineData("[[chat:abc]]")]
    [InlineData("[[chat:1")]
    [InlineData("[[chatgpt:404]]")]
    [InlineData("[[snapshot:18]]")]
    [InlineData("[[codex:missing]]")]
    [InlineData("[[chat:1]][[chat:2]][[chat:3]][[chat:4]]")]
    public void MissingAndMalformedReferencesStopGeneration(string reference)
    {
        using var db=Open();
        Assert.Throws<ArgumentException>(()=>ThreadReferences.Resolve(reference,db,new ArchiveCatalog(Root)));
    }
    [Fact]
    public void AReferencedTranscriptCannotFetchAnotherReferencedChat()
    {
        using var db=Open();
        var inner=db.Append(null,LocalModel.Coder,"Private","NoNestedLookup",null,"");
        var outer=db.Append(null,LocalModel.Coder,$"[[chat:{inner}]]","Public answer",null,"");
        var evidence=ThreadReferences.Resolve($"[[chat:{outer}]]",db)!;
        Assert.Contains("Public answer",evidence.Text);
        Assert.DoesNotContain("NoNestedLookup",evidence.Text);
    }
    [Fact]
    public void DeletedChatIdIsNotReassigned()
    {
        using var db=Open();
        var first=db.Append(null,LocalModel.Coder,"Old","a",null,"");
        db.DeleteChat(first);
        long second=db.Append(null,LocalModel.Coder,"New","b",null,"");
        Assert.NotEqual(first,second);
        Assert.Throws<ArgumentException>(()=>ThreadReferences.Resolve($"[[chat:{first}]]",db));
    }

    [Theory]
    [InlineData(LocalModel.Coder)]
    [InlineData(LocalModel.Vision)]
    public void PrivateNotesAndPrivateTurnsRequireOptIn(string model)
    {
        var memory=new PersonalMemory("Robin","Example","Concise","Assistant","UniqueSensitiveMarker");
        Turn prior=new(1,model,"[[private]] last request","PrivateTurnMarker",null,"");
        var ordinary=ContextBuilder.Build([prior],model,"hello",null,memory);
        Assert.DoesNotContain(ordinary,msg=>msg.Content.Contains("UniqueSensitiveMarker")||msg.Content.Contains("PrivateTurnMarker"));
        var chosen=ContextBuilder.Build([prior],model,"[[private]] recall",null,memory);
        Assert.Contains("UniqueSensitiveMarker",chosen.First().Content);
    }
    [Fact]
    public void MixedChatAndProjectEvidenceHasSeparateLabels()
    {
        var messages=ContextBuilder.Build([],LocalModel.Coder,"[[file:test.txt]] [[chat:3]] compare",null,null,
            new("chat data","old chat"),new("file data","test.txt"),new("test.pdf"));
        Assert.Equal("system",messages.First().Role);
        Assert.Equal("user",messages.Last().Role);
        Assert.DoesNotContain("file data",messages.First().Content);
        Assert.Contains("file data",messages.Last().Content);
        Assert.Contains("chat data",messages.Last().Content);
        Assert.EndsWith("compare",messages.Last().Content);
    }
    [Fact]
    public void HistoryUsesAtMostEightRecentExchanges()
    {
        var turns=Enumerable.Range(0,12).Select(i=>new Turn(i,LocalModel.Coder,$"Question {i}","answer",null,"")).ToList();
        var messages=ContextBuilder.Build(turns,LocalModel.Coder,"Now",null);
        Assert.Equal(18,messages.Count);
        Assert.Equal("Question 4",messages[1].Content);
    }
    [Fact]
    public void ContextLimitDoesNotSilentlyDiscardExplicitFiles()
    {
        Assert.Throws<ArgumentException>(()=>ContextBuilder.Build([],LocalModel.Coder,"question",null,null,null,new(new string('x',18000),"big")));
    }
    [Fact]
    public void UserProfileDoesNotBecomeTrainingData()
    {
        using var db=Open();
        db.SaveMemory(new("Robin","PersonalMarker"));
        db.Append(null,LocalModel.Coder,"who","answer",null,"");
        Assert.Empty(db.Examples());
        Assert.True(db.Approve("A","B"));
        var file=Path.Combine(Root,"output.jsonl");
        db.Export(file,[db.Examples()[0].Id]);
        Assert.DoesNotContain("PersonalMarker",File.ReadAllText(file));
        Assert.Throws<IOException>(()=>db.Export(file,[db.Examples()[0].Id]));
    }
    [Fact]
    public void RepeatedRememberIsCaseInsensitive()
    {
        using var db=Open();
        Assert.True(db.Remember("I prefer short answers."));
        Assert.False(db.Remember("  I PREFER short ANSWERS.  "));
        Assert.Equal("I prefer short answers.",db.ReadMemory().Facts);
    }
}
