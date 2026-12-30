using Jarvis.Core;
using System.Text;

namespace Jarvis.Tests;

public class DocumentTests
{
    [Theory]
    [InlineData("Can you give me a PDF?", "document.pdf")]
    [InlineData("Give me a txt file", "document.txt")]
    [InlineData("Give me a PDF of notes.txt", "document.pdf")]
    [InlineData("Create a PDF from briefing.pdf", "document.pdf")]
    [InlineData("Convert briefing.pdf to text file", "document.txt")]
    [InlineData("Make a txt file of report.pdf", "document.txt")]
    [InlineData("make a text file of the notes", "document.txt")]
    [InlineData("Create report.PDF with the totals", "report.PDF")]
    [InlineData("Produce a Markdown file about the design", "document.md")]
    [InlineData("Export these rows as CSV", "document.csv")]
    [InlineData("Turn these notes into a PDF", "document.pdf")]
    [InlineData("Write Options.cs with the defaults", "Options.cs")]
    [InlineData("Create theme.css", "theme.css")]
    [InlineData("Save results.json", "results.json")]
    [InlineData("/pdf weekly.PDF", "weekly.PDF")]
    [InlineData("/txt this is a test", "document.txt")]
    [InlineData("/file data.csv", "data.csv")]
    [InlineData("[[file:input.txt]] Write a PDF summary", "document.pdf")]
    [InlineData("[[chat:2]] give me a TXT", "document.txt")]
    public void CreationRequestsOpenTheRightPreview(string request,string expected)
        =>Assert.Equal(expected,FileDraft.Detect(request)?.Name);

    [Theory]
    [InlineData("Tell me about a PDF")]
    [InlineData("How do I create a PDF?")]
    [InlineData("Please do not create a PDF")]
    [InlineData("Read chapter.pdf")]
    [InlineData("Review [[file:guide.txt]]")]
    [InlineData("Give me a summary of contract.pdf")]
    [InlineData("Write a review of version.cs")]
    [InlineData("Explain the architecture")]
    [InlineData("What is the difference between TXT and PDF?")]
    [InlineData("Create a class with two fields")]
    [InlineData("Discuss how to save a PDF")]
    public void OrdinaryConversationDoesNotRequestWrites(string request)=>Assert.Null(FileDraft.Detect(request));

    [Theory]
    [InlineData("Give me a PDF containing only the inventory label.", "Return only the inventory label.")]
    [InlineData("/txt note.txt The shopping list","Write the following content:\nThe shopping list")]
    [InlineData("Create a text file with only this value","Return only this value")]
    public void DesktopHandlesDocumentFormat(string prompt,string expected)
        =>Assert.Equal(expected,FileDraft.Detect(prompt)!.ContentQuestion(prompt));

    [Fact]
    public void ContentRemovesOnlyOneOuterCodeFence()
    {
        string fence="\x60\x60\x60";
        Assert.Equal("int x = 1;",FileDraft.Body(fence+"cs\r\nint x = 1;\r\n"+fence));
        var prose="Example\n"+fence+"txt\nhello\n"+fence;
        Assert.Equal(prose,FileDraft.Body(prose));
    }
    [Fact]
    public void PlainTextRetainsMixedNewlinesAndUnicode()
    {
        string content="Пример\n日本語\r\ncafé 🙂";
        Assert.Equal(Encoding.UTF8.GetBytes(content),FileDraft.Encode("readme.md",content));
    }
    [Theory]
    [InlineData("empty.pdf")]
    [InlineData("empty.txt")]
    public void RejectBlankOutput(string path)=>Assert.Throws<ArgumentException>(()=>FileDraft.Encode(path,"   "));
    [Fact]
    public void LongUnbrokenTextPaginates()
    {
        var bytes=FileDraft.Encode("layout.pdf","# Title\n"+new string('m',5200)+"\nEnd marker");
        using var doc=UglyToad.PdfPig.PdfDocument.Open(bytes);
        Assert.True(doc.NumberOfPages>1);
        Assert.Contains("Endmarker",doc.GetPage(doc.NumberOfPages).Text.Replace(" ",""));
    }
}
