using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace Jarvis.Core;

// Only public response text and events observed by the desktop are captured here.
public sealed class OfficeActivity
{
    public DateTimeOffset Started {get;init;}=DateTimeOffset.Now;
    public DateTimeOffset? FirstText {get;set;}
    public DateTimeOffset? Finished {get;set;}
    public string Step {get;init;}="";
    public string Assignment {get;init;}="";
    public string Evidence {get;init;}="";
    public string[] Inputs {get;init;}=[];
    public bool Planning {get;init;}
    public string PlanJson {get;set;}="";
    public long Tokens {get;set;}
    [JsonIgnore] public string ReplySoFar {get;set;}="";

    public static OfficeActivity Begin(OfficeJob job,int actor,bool planning,Dispatch[] previous)
    {
        var member=OfficeTeam.Members[actor];
        var ticket=job.Tickets.FirstOrDefault(t=>t.State==JobState.Working&&t.Owner==actor);
        string assignment=planning?"Available team · "+OfficeTeam.Names(TicketPlan.Available(job.Crew)):
            ticket!=null?TicketPlan.Assignment(job,ticket):job.Goal;
        var inputs=previous.Select(source=>{
            var record=job.Handoffs.LastOrDefault(h=>h.Message==job.Messages.IndexOf(source)&&h.To==member.Name);
            return source.From+(record==null?"":$" · {record.Count:N0} of {source.Text.Length:N0} characters");
        }).ToArray();
        var activity=new OfficeActivity{
            Planning=planning,Assignment=assignment,Inputs=inputs,Evidence=job.Evidence,
            Step=planning?"Plan and assign tickets":actor==OfficeTeam.Lead?"Combine team results":
                ticket==null?member.Role+" · direct assignment":ticket.Key(job)+" · "+ticket.Title
        };
        job.Active[member.Name]=activity;
        return activity;
    }

    // Complete fields can be previewed before the object closes. Only TicketPlan.Parse
    // validates and commits a plan. A preview never starts work.
    public static List<string> Preview(string partial)
    {
        var rows=new List<string>();
        var reader=new Utf8JsonReader(Encoding.UTF8.GetBytes(partial),false,default);
        string? key=null;
        string owner="";
        try
        {
            while(reader.Read()&&rows.Count<12)
            {
                if(reader.TokenType==JsonTokenType.PropertyName)key=reader.GetString();
                else if(reader.TokenType==JsonTokenType.StartObject)owner="";
                else if(reader.TokenType==JsonTokenType.String)
                {
                    string value=reader.GetString()!;
                    if(key=="plan")rows.Add(value);
                    if(key=="owner")owner=value;
                    if(key=="title")rows.Add((owner==""?"Ticket":owner)+" · "+value);
                }
                else if(key=="after"&&reader.TokenType==JsonTokenType.Number&&reader.TryGetInt32(out int n)&&n>0)
                    rows.Add("Depends on ticket "+n);
            }
        }
        catch(JsonException){ /* Keep only fields seen before a malformed fragment. */ }
        return rows;
    }
}
