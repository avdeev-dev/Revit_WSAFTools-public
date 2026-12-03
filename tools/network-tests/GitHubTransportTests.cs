using System;
using System.IO;
using System.Net;
using System.Net.Http;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using VKiPT.Utilities;

static class GitHubTransportTests
{
    const string Url = "https://api.github.com/repos/example/project";

    sealed class Handler : HttpMessageHandler
    {
        readonly Func<HttpRequestMessage, CancellationToken, Task<HttpResponseMessage>> send;
        public Handler(Func<HttpRequestMessage, CancellationToken, Task<HttpResponseMessage>> send)
        { this.send = send; }
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken token)
        { return send(request, token); }
    }

    static HttpResponseMessage Reply(HttpStatusCode status, string body = "")
    {
        return new HttpResponseMessage(status) { Content = new StringContent(body, Encoding.UTF8) };
    }

    static bool Throws<T>(Action action, string message = null) where T : Exception
    {
        try { action(); }
        catch (T ex) { return message == null || ex.Message.Contains(message); }
        return false;
    }

    public static void Run(Action<bool, string> check)
    {
        using (var h = new GitHubTransport(new Handler((r, c) =>
        {
            check(r.Headers.Authorization?.Parameter == "test-token" &&
                r.Headers.UserAgent.ToString().Contains("WSaF-Tools-Revit"), "HTTP request headers");
            return Task.FromResult(Reply(HttpStatusCode.OK, "данные"));
        })))
            check(h.Get(Url, "test-token", 1000) == "данные", "HTTP UTF-8 response");

        int hops = 0;
        using (var h = new GitHubTransport(new Handler((r, c) =>
        {
            if (hops++ == 0)
            {
                var response = Reply(HttpStatusCode.Redirect);
                response.Headers.Location = new Uri("https://assets.example.org/signed");
                return Task.FromResult(response);
            }
            check(r.Headers.Authorization == null, "HTTP redirect strips credentials");
            return Task.FromResult(Reply(HttpStatusCode.OK, "asset"));
        })))
            check(h.Get(Url, "test-token", 1000) == "asset" && hops == 2, "HTTP GET redirect");

        using (var h = new GitHubTransport(new Handler((r, c) =>
        {
            var response = Reply(HttpStatusCode.Redirect);
            response.Headers.Location = new Uri("http://assets.example.org/insecure");
            return Task.FromResult(response);
        })))
            check(Throws<InvalidOperationException>(() => h.Get(Url, "", 1000), "HTTPS"),
                "HTTP insecure redirect rejected");

        using (var h = new GitHubTransport(new Handler((r, c) =>
        {
            var response = Reply(HttpStatusCode.Redirect);
            response.Headers.Location = new Uri(Url);
            return Task.FromResult(response);
        })))
        {
            check(Throws<InvalidOperationException>(() => h.Get(Url, "", 1000), "перенаправление"),
                "HTTP redirect limit");
            check(Throws<InvalidOperationException>(() => h.Send(Url, "PUT", "{}", "", 1000), "перенаправление"),
                "HTTP write not replayed");
        }

        using (var h = new GitHubTransport(new Handler((r, c) =>
            Task.FromResult(Reply(HttpStatusCode.NotFound)))))
            check(Throws<InvalidOperationException>(() => h.Get(Url, "", 1000), "404"), "HTTP 404 contract");

        using (var h = new GitHubTransport(new Handler(async (r, c) =>
        {
            await Task.Delay(Timeout.Infinite, c).ConfigureAwait(false);
            return Reply(HttpStatusCode.OK);
        })))
            check(Throws<TimeoutException>(() => h.Get(Url, "", 50)), "HTTP request timeout");

        using (var h = new GitHubTransport(new Handler(async (r, c) =>
        {
            check(r.Method == HttpMethod.Put && await r.Content.ReadAsStringAsync().ConfigureAwait(false) == "{}",
                "HTTP JSON write contract");
            return Reply(HttpStatusCode.OK, "saved");
        })))
            check(h.Send(Url, "PUT", "{}", "test-token", 1000) == "saved", "HTTP write response");

        string dir = Path.Combine(Path.GetTempPath(), "vkipt-http-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(dir);
        string file = Path.Combine(dir, "package.zip");
        try
        {
            File.WriteAllText(file, "previous");
            using (var h = new GitHubTransport(new Handler((r, c) =>
            {
                var response = Reply(HttpStatusCode.OK, "short");
                response.Content.Headers.ContentLength = 100;
                return Task.FromResult(response);
            })))
                check(Throws<InvalidDataException>(() => h.Download(Url, "", file, 1000)) &&
                    File.ReadAllText(file) == "previous" && Directory.GetFiles(dir).Length == 1,
                    "HTTP truncated download preserves old file");

            using (var h = new GitHubTransport(new Handler((r, c) =>
            {
                var response = Reply(HttpStatusCode.OK, "oversize");
                response.Content.Headers.ContentLength = 101L * 1024 * 1024;
                return Task.FromResult(response);
            })))
                check(Throws<InvalidDataException>(() => h.Download(Url, "", file, 1000)) &&
                    File.ReadAllText(file) == "previous" && Directory.GetFiles(dir).Length == 1,
                    "HTTP size cap preserves old file");

            int requests = 0;
            using (var h = new GitHubTransport(new Handler((r, c) =>
            {
                requests++;
                return Task.FromResult(r.Headers.Authorization == null
                    ? Reply(HttpStatusCode.OK, "new") : Reply(HttpStatusCode.Forbidden));
            })))
            {
                h.Download(Url, "test-token", file, 1000);
                check(requests == 2 && File.ReadAllText(file) == "new" && Directory.GetFiles(dir).Length == 1,
                    "HTTP authenticated fallback and atomic replacement");
            }
        }
        finally { Directory.Delete(dir, true); }
    }
}
