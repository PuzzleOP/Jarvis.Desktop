namespace Jarvis.Core;

public record OfficeDraft(long Scope,string Goal,int Team,bool Parallel,string Target,string Context,
    string Instructions,string Memory,bool Visible,string Model=LocalModel.Coder,bool Delegate=true,bool ReviewFirst=false,bool Board=false,int Version=0);
