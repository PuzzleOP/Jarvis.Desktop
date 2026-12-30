using System.Net;
using System.Text.Json;
using Jarvis.Core;

namespace Jarvis.Tests;

public class ModelTests
{
    sealed class Stub(string body) : HttpMessageHandler
    {
        public string? RequestBody {get;private set;}
        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request,CancellationToken token)
        {
            Assert.Equal("127.0.0.1",request.RequestUri!.Host);
            Assert.Equal("/api/chat",request.RequestUri.AbsolutePath);
            RequestBody=await request.Content!.ReadAsStringAsync(token);
            return new HttpResponseMessage(HttpStatusCode.OK){Content=new StringContent(body)};
        }
    }

    [Fact]
    public async Task EmptyVisibleResponseAtLimitReportsSpecificError()
    {
        using var model=new LocalModel(new Stub("""{"message":{"content":""},"done":true,"done_reason":"length"}"""));
        var error=await Assert.ThrowsAsync<InvalidOperationException>(()=>model.Chat(LocalModel.Vision,[],_=>{},default));
        Assert.Contains("token limit",error.Message);
    }
    [Fact]
    public async Task IncompleteVisibleAnswerIsMarked()
    {
        using var model=new LocalModel(new Stub("""{"message":{"content":"part"},"done":true,"done_reason":"length"}"""));
        var reply=await model.Chat(LocalModel.Coder,[],_=>{},default);
        Assert.True(reply.Truncated);
        Assert.Equal("part",reply.Text);
    }
    [Fact]
    public async Task ProjectRequestKeepsFormattingOutsideTheModel()
    {
        var handler=new Stub("""{"message":{"content":"Orchard"},"done":true,"done_reason":"stop"}""");
        using var model=new LocalModel(handler);
        const string prompt="[[file:input.txt]] Give me a PDF containing only the label.";
        var messages=ContextBuilder.Build([],LocalModel.Coder,prompt,null,null,null,
            new("Label is Orchard","input.txt"),FileDraft.Detect(prompt));
        var reply=await model.Chat(LocalModel.Coder,messages,_=>{},default);
        Assert.Equal("Orchard",reply.Text);
        using var request=JsonDocument.Parse(handler.RequestBody!);
        var question=request.RootElement.GetProperty("messages")[1].GetProperty("content").GetString()!;
        Assert.DoesNotContain("PDF",question);
        Assert.Contains("Orchard",question);
        Assert.EndsWith("Return only the label.",question);
        Assert.DoesNotContain("[[file:",question);
    }
    [Fact]
    public async Task UnapprovedModelDoesNotReceiveAnyMessages()
    {
        var handler=new Stub("");
        using var model=new LocalModel(handler);
        await Assert.ThrowsAsync<ArgumentException>(()=>model.Chat("other:cloud",[new("user","example")],_=>{},default));
        Assert.Null(handler.RequestBody);
    }
}
