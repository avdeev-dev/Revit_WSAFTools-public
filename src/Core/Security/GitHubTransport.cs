using System;
using System.IO;
using System.Net;
using System.Net.Http;
using System.Net.Http.Headers;
using System.Text;
using System.Threading;
using System.Threading.Tasks;

namespace VKiPT.Utilities
{
    // One transport per session. No Revit API, UI synchronization context or global TLS changes.
    internal sealed class GitHubTransport : IDisposable
    {
        const long MaxDownload = 100L * 1024 * 1024;
        const long MaxText = 16L * 1024 * 1024;
        readonly HttpClient client;

        internal GitHubTransport(HttpMessageHandler handler)
        {
            client = new HttpClient(handler) { Timeout = Timeout.InfiniteTimeSpan };
        }

        internal static GitHubTransport Create()
        {
            return new GitHubTransport(new HttpClientHandler
            {
                AllowAutoRedirect = false,
                UseCookies = false
            });
        }

        public void Dispose() { client.Dispose(); }

        static Uri CheckedUri(string url)
        {
            Uri uri;
            if (!Uri.TryCreate(url, UriKind.Absolute, out uri) ||
                uri.Scheme != Uri.UriSchemeHttps || !string.IsNullOrEmpty(uri.UserInfo))
                throw new InvalidOperationException("GitHub: требуется HTTPS-адрес без учётных данных.");
            return uri;
        }

        static bool TokenHost(Uri uri)
        {
            return uri.IsDefaultPort && (uri.IdnHost == "api.github.com" ||
                uri.IdnHost == "github.com" || uri.IdnHost == "raw.githubusercontent.com");
        }

        sealed class StatusError : InvalidOperationException
        {
            public readonly int Code;
            public StatusError(int code, string message) : base(message) { Code = code; }
        }

        static StatusError Error(HttpStatusCode status)
        {
            int code = (int)status;
            string message;
            switch (code)
            {
                case 401: message = "GitHub: неверный токен (401)."; break;
                case 403: message = "GitHub: нет доступа или исчерпан лимит запросов (403)."; break;
                case 404: message = "GitHub: репозиторий, ветка или файл не найдены (404)."; break;
                case 422: message = "GitHub отклонил данные (422)."; break;
                default: message = "GitHub ответил " + code + "."; break;
            }
            // Do not put remote bodies, signed asset URLs or credentials into Revit logs.
            return new StatusError(code, message);
        }

        static bool Redirect(int status)
        {
            return status == 301 || status == 302 || status == 303 || status == 307 || status == 308;
        }

        async Task<HttpResponseMessage> Open(string url, string token, string accept,
            HttpMethod method, string json, CancellationToken cancellation)
        {
            Uri uri = CheckedUri(url);
            for (int hop = 0; ; hop++)
            {
                cancellation.ThrowIfCancellationRequested();
                HttpResponseMessage response;
                using (var request = new HttpRequestMessage(method, uri))
                {
                    request.Headers.UserAgent.ParseAdd("WSaF-Tools-Revit");
                    request.Headers.Accept.ParseAdd(accept);
                    // Never forward credentials to a redirect or an external asset host.
                    if (hop == 0 && TokenHost(uri) && !string.IsNullOrWhiteSpace(token))
                        request.Headers.Authorization = new AuthenticationHeaderValue("token", token.Trim());
                    if (json != null)
                        request.Content = new StringContent(json, Encoding.UTF8, "application/json");
                    response = await client.SendAsync(request, HttpCompletionOption.ResponseHeadersRead,
                        cancellation).ConfigureAwait(false);
                }
                if (response.IsSuccessStatusCode) return response;
                using (response)
                {
                    int status = (int)response.StatusCode;
                    if (!Redirect(status)) throw Error(response.StatusCode);
                    // Never automatically replay writes to permissions or issues.
                    if (method != HttpMethod.Get || hop >= 5 || response.Headers.Location == null)
                        throw new InvalidOperationException("GitHub: недопустимое перенаправление (" + status + ").");
                    uri = CheckedUri(new Uri(uri, response.Headers.Location).AbsoluteUri);
                }
            }
        }

        static async Task Copy(HttpResponseMessage response, Stream target, long limit,
            CancellationToken cancellation)
        {
            if (response.Content == null) throw new InvalidOperationException("Пустой ответ GitHub.");
            long? expected = response.Content.Headers.ContentLength;
            if (expected.HasValue && expected.Value > limit)
                throw new InvalidDataException("Ответ GitHub превышает допустимый размер.");
            // Disposing the response also interrupts blocked reads on legacy framework handlers.
            using (cancellation.Register(() => { try { response.Dispose(); } catch { } }))
            using (var source = await response.Content.ReadAsStreamAsync().ConfigureAwait(false))
            {
                if (source == null) throw new InvalidOperationException("Пустой ответ GitHub.");
                byte[] buffer = new byte[81920];
                long total = 0;
                for (;;)
                {
                    cancellation.ThrowIfCancellationRequested();
                    int count = await source.ReadAsync(buffer, 0, buffer.Length, cancellation).ConfigureAwait(false);
                    if (count == 0) break;
                    total += count;
                    if (total > limit) throw new InvalidDataException("Ответ GitHub превышает допустимый размер.");
                    await target.WriteAsync(buffer, 0, count, cancellation).ConfigureAwait(false);
                }
                cancellation.ThrowIfCancellationRequested();
                if (expected.HasValue && total != expected.Value)
                    throw new InvalidDataException("Ответ GitHub получен не полностью.");
            }
        }

        static async Task<T> WithTimeout<T>(int timeoutMs, Func<CancellationToken, Task<T>> operation)
        {
            if (timeoutMs <= 0) throw new ArgumentOutOfRangeException(nameof(timeoutMs));
            using (var cts = new CancellationTokenSource(timeoutMs))
            {
                try { return await operation(cts.Token).ConfigureAwait(false); }
                catch (Exception) when (cts.IsCancellationRequested)
                {
                    throw new TimeoutException("Нет полного ответа от GitHub за отведённое время.");
                }
                catch (HttpRequestException)
                {
                    throw new InvalidOperationException("Сеть недоступна: не удалось выполнить запрос к GitHub.");
                }
            }
        }

        async Task<string> ReadText(string url, string token, HttpMethod method, string json, int timeoutMs)
        {
            return await WithTimeout(timeoutMs, async cancellation =>
            {
                using (var response = await Open(url, token, "application/vnd.github+json",
                    method, json, cancellation).ConfigureAwait(false))
                using (var output = new MemoryStream())
                {
                    await Copy(response, output, MaxText, cancellation).ConfigureAwait(false);
                    output.Position = 0;
                    using (var reader = new StreamReader(output, Encoding.UTF8))
                        return reader.ReadToEnd();
                }
            }).ConfigureAwait(false);
        }

        internal string Get(string url, string token, int timeoutMs)
        {
            return ReadText(url, token, HttpMethod.Get, null, timeoutMs).GetAwaiter().GetResult();
        }

        internal string Send(string url, string method, string json, string token, int timeoutMs)
        {
            return ReadText(url, token, new HttpMethod(method), json ?? "", timeoutMs).GetAwaiter().GetResult();
        }

        async Task<bool> DownloadAttempt(string url, string token, string temp, CancellationToken cancellation)
        {
            using (var response = await Open(url, token, "application/octet-stream", HttpMethod.Get,
                null, cancellation).ConfigureAwait(false))
            using (var output = new FileStream(temp, FileMode.CreateNew, FileAccess.Write, FileShare.None,
                81920, true))
            {
                await Copy(response, output, MaxDownload, cancellation).ConfigureAwait(false);
                await output.FlushAsync(cancellation).ConfigureAwait(false);
            }
            return true;
        }

        internal void Download(string url, string token, string file, int timeoutMs)
        {
            string target = Path.GetFullPath(file);
            string temp = target + "." + Guid.NewGuid().ToString("N") + ".part";
            try
            {
                WithTimeout(timeoutMs, async cancellation =>
                {
                    try { return await DownloadAttempt(url, token, temp, cancellation).ConfigureAwait(false); }
                    catch (StatusError ex) when (!string.IsNullOrWhiteSpace(token) &&
                        (ex.Code == 401 || ex.Code == 403))
                    {
                        // Authentication failures only. Do not retry I/O, timeout or corrupt responses.
                        return await DownloadAttempt(url, "", temp, cancellation).ConfigureAwait(false);
                    }
                }).GetAwaiter().GetResult();
                // A failed download never replaces an existing package.
                if (File.Exists(target)) File.Replace(temp, target, null);
                else File.Move(temp, target);
            }
            finally
            {
                try { if (File.Exists(temp)) File.Delete(temp); } catch { }
            }
        }
    }
}
