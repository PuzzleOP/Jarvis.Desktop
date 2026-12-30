using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using System.Diagnostics;

namespace Jarvis.Core;

public record Message(string Role, string Content, byte[]? Image = null);
public record Reply(string Text, double FirstTokenSeconds, double Seconds, long OutputTokens,
    double OutputRate, long PromptTokens, double InputRate, double LoadSeconds, bool Truncated);

public sealed class LocalModel : IDisposable
{
    public const string Coder = "qwen3-coder:30b";
    public const string Vision = "qwen3-vl:8b";
    public const int Context = 8192;
    readonly HttpClient client;
    readonly bool cpuOnly;
    public LocalModel(HttpMessageHandler? testTransport = null,bool cpuOnly=false)
    {
        this.cpuOnly=cpuOnly;
        client = new HttpClient(testTransport ?? new HttpClientHandler { AllowAutoRedirect = false, UseProxy = false })
        {
            BaseAddress = new Uri("http://127.0.0.1:11434/api/"), Timeout = TimeSpan.FromMinutes(5)
        };
    }

    public async Task<string[]> Models(CancellationToken token)
    {
        using var doc = await client.GetFromJsonAsync<JsonDocument>("tags", token);
        return doc!.RootElement.GetProperty("models").EnumerateArray()
            .Select(m => m.GetProperty("name").GetString()!).Where(m => m is Coder or Vision).ToArray();
    }

    public async Task<Reply> Chat(string model, IReadOnlyList<Message> messages, Action<string> onText,
        CancellationToken token, int limit = 1536, double temperature = 0.25, int coderLayers = 31, object? format = null, bool officeText = false)
    {
        if (model is not (Coder or Vision)) throw new ArgumentException("Select a supported local model.");
        if (model != Vision && messages.Any(m => m.Image != null))
            throw new ArgumentException("Choose Qwen Vision for images.");

        var payload = new {
            model, stream = true, think = false, keep_alive = "5m",
            options = new { num_ctx = Context, num_predict = limit, temperature, seed = 42,
                num_gpu = cpuOnly ? 0 : model == Coder ? coderLayers : -1 },
            messages = messages.Select(m => new { role = m.Role, content = m.Content,
                images = m.Image is null ? null : new[] { Convert.ToBase64String(m.Image) } })
        };
        var requestBody=JsonSerializer.SerializeToNode(payload)!.AsObject();
        // The vision chat template may exhaust the output budget on office requests.
        // Use constrained text completion for the office only. Chat and images keep their template.
        bool direct=model==Vision&&(officeText||format!=null)&&messages.All(m=>m.Image==null);
        bool quoted=direct&&format==null;
        var encoded=new System.Text.StringBuilder();
        if(direct)
        {
            requestBody.Remove("messages");
            requestBody.Remove("think");
            requestBody["raw"]=true;
            string prompt=string.Join("\n\n",messages.Select(m=>m.Content));
            if(quoted)format=new {type="string"};
            requestBody["prompt"]=prompt+(quoted?"\nReturn your full answer as one JSON string.\nAnswer:":"\nJSON:");
        }
        if(format!=null)requestBody["format"]=JsonSerializer.SerializeToNode(format);
        using var request = new HttpRequestMessage(HttpMethod.Post, direct?"generate":"chat") { Content = JsonContent.Create(requestBody) };
        var watch = Stopwatch.StartNew();
        using var response = await client.SendAsync(request, HttpCompletionOption.ResponseHeadersRead, token);
        if (!response.IsSuccessStatusCode)
        {
            if (response.StatusCode == HttpStatusCode.NotFound)
                throw new InvalidOperationException("The selected model is missing from Ollama.");
            throw new InvalidOperationException($"Ollama returned {(int)response.StatusCode}. Check its model and memory settings.");
        }
        using var reader = new StreamReader(await response.Content.ReadAsStreamAsync(token));
        var text = new System.Text.StringBuilder();
        double? first = null;
        while (await reader.ReadLineAsync(token) is { } line)
        {
            if (string.IsNullOrWhiteSpace(line)) continue;
            using var doc = JsonDocument.Parse(line);
            var item = doc.RootElement;
            if (item.TryGetProperty("error", out var err)) throw new InvalidOperationException(err.GetString());
            string? fragment=direct
                ? (item.TryGetProperty("response",out var value)?value.GetString():null)
                : (item.TryGetProperty("message",out var msg)&&msg.TryGetProperty("content",out var content)?content.GetString():null);
            if(quoted)
            {
                encoded.Append(fragment);
                bool finished=item.TryGetProperty("done",out var final)&&final.GetBoolean();
                string decoded=ReadVisibleString(encoded.ToString(),finished&&(!item.TryGetProperty("done_reason",out var why)||why.GetString()!="length"));
                fragment=decoded.Length>text.Length?decoded[text.Length..]:null;
            }
            if (fragment is { Length: > 0 } part)
            {
                first ??= watch.Elapsed.TotalSeconds;
                text.Append(part);
                onText(part);
            }
            if (!item.TryGetProperty("done", out var done) || !done.GetBoolean()) continue;
            if(text.Length==0 && item.TryGetProperty("done_reason",out var finish) && finish.GetString()=="length")
                throw new InvalidOperationException("The model reached its token limit before returning an answer. Try a shorter request or switch models. Your draft was kept.");
            if (text.Length == 0) throw new InvalidOperationException("Ollama returned no answer.");
            long N(string key) => item.TryGetProperty(key, out var value) && value.TryGetInt64(out var n) ? n : 0;
            double Rate(string key) => N(key + "_duration") is > 0 and var ns ? N(key + "_count") * 1e9 / ns : 0;
            return new Reply(text.ToString(), first!.Value, watch.Elapsed.TotalSeconds, N("eval_count"), Rate("eval"),
                N("prompt_eval_count"), Rate("prompt_eval"), N("load_duration") / 1e9,
                item.TryGetProperty("done_reason", out var reason) && reason.GetString() == "length");
        }
        throw new EndOfStreamException("Ollama disconnected before the reply was complete.");
    }
    // A streamed token can end partway through a JSON escape or surrogate pair.
    // Only emit a fully decodable prefix, then require a complete string on normal completion.
    static string ReadVisibleString(string input,bool finished)
    {
        string raw=input.Trim();
        if(raw.Length==0&&!finished)return "";
        try
        {
            if(finished)return JsonSerializer.Deserialize<string>(raw)??"";
            int slash=0;
            for(int i=raw.Length-2;i>=0&&raw[i]=='\\';i--)slash++;
            bool closed=raw.Length>=2&&raw[^1]=='"'&&slash%2==0;
            return JsonSerializer.Deserialize<string>(closed?raw:input+"\"")??"";
        }
        catch(JsonException) when(!finished){return "";}
    }
    public void Dispose() => client.Dispose();
}
