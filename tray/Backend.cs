using System;
using System.Diagnostics;
using System.IO;
using System.Net.Http;
using System.Threading.Tasks;
using System.Web.Script.Serialization;

namespace AgentQuota
{
    internal sealed class QuotaBackend : IDisposable
    {
        private readonly HttpClient client = new HttpClient(new HttpClientHandler
        {
            UseProxy = false,
            AllowAutoRedirect = false
        }) { Timeout = TimeSpan.FromSeconds(5) };

        private readonly JavaScriptSerializer json = new JavaScriptSerializer();
        private Process child;
        private bool disposed;

        public Uri Address { get; private set; }

        public async Task<QuotaSnapshot> ReadAsync(bool refresh, string language = null)
        {
            if (Address == null)
                Address = await StartOrReuseAsync();

            try
            {
                var uri = new Uri(Address, language != null ? "api/language" : refresh ? "api/refresh" : "api/quotas");
                using (var request = new HttpRequestMessage(language != null || refresh ? HttpMethod.Post : HttpMethod.Get, uri))
                {
                    if (language != null) request.Content = new StringContent(language);
                    using (var response = await client.SendAsync(request))
                    {
                        response.EnsureSuccessStatusCode();
                        var snapshot = json.Deserialize<QuotaSnapshot>(await response.Content.ReadAsStringAsync());
                        if (snapshot == null || snapshot.providers == null)
                            throw new InvalidOperationException("The local service did not return quota.");
                        return snapshot;
                    }
                }
            }
            catch
            {
                if (language == null) Address = null;
                throw;
            }
        }

        private async Task<Uri> StartOrReuseAsync()
        {
            const string prefix = "AGENT_QUOTA_URL=";
            if (disposed) throw new ObjectDisposedException("QuotaBackend");
            StopChild();
            var completion = new TaskCompletionSource<Uri>(TaskCreationOptions.RunContinuationsAsynchronously);
            var start = new ProcessStartInfo(FindNode(), "server.mjs --tray")
            {
                WorkingDirectory = AppDomain.CurrentDomain.BaseDirectory,
                UseShellExecute = false,
                CreateNoWindow = true,
                RedirectStandardInput = true,
                RedirectStandardOutput = true,
                RedirectStandardError = true
            };
            var process = new Process { StartInfo = start };
            process.OutputDataReceived += delegate(object sender, DataReceivedEventArgs args)
            {
                if (args.Data == null)
                {
                    completion.TrySetException(new InvalidOperationException("The local service could not start."));
                    return;
                }

                Uri url;
                if (args.Data.StartsWith(prefix, StringComparison.Ordinal)
                    && Uri.TryCreate(args.Data.Substring(prefix.Length), UriKind.Absolute, out url)
                    && url.Scheme == Uri.UriSchemeHttp && url.Host == "127.0.0.1")
                    completion.TrySetResult(url);
            };
            process.ErrorDataReceived += delegate { };

            try
            {
                process.Start();
                child = process;
                process.BeginOutputReadLine();
                process.BeginErrorReadLine();
                if (await Task.WhenAny(completion.Task, Task.Delay(8000)) != completion.Task)
                    throw new TimeoutException("The local service timed out during startup.");
                return await completion.Task;
            }
            catch
            {
                if (child == process) StopChild();
                else process.Dispose();
                throw;
            }
        }

        private static string FindNode()
        {
            var path = Environment.GetEnvironmentVariable("PATH") ?? "";
            foreach (var entry in path.Split(Path.PathSeparator))
            {
                var directory = entry.Trim().Trim('"');
                if (directory.Length < 3 || directory[1] != ':' || directory[2] != '\\') continue;
                var candidate = Path.Combine(directory, "node.exe");
                if (File.Exists(candidate)) return candidate;
            }
            var defaultPath = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles), "nodejs", "node.exe");
            if (File.Exists(defaultPath)) return defaultPath;
            throw new FileNotFoundException("Node.js 22 or newer was not found.");
        }

        private void StopChild()
        {
            var process = child;
            child = null;
            if (process == null) return;
            // The child listens for EOF only if it started a server of its own.
            try { process.StandardInput.Close(); }
            catch (IOException) { }
            catch (InvalidOperationException) { }
            process.Dispose();
        }

        public void Dispose()
        {
            disposed = true;
            client.Dispose();
            StopChild();
        }
    }

    internal sealed class QuotaSnapshot
    {
        public string language { get; set; }
        public QuotaProvider[] providers { get; set; }
    }

    internal sealed class QuotaProvider
    {
        public string id { get; set; }
        public QuotaGroup[] groups { get; set; }
        public string updatedAt { get; set; }
        public bool busy { get; set; }
        public QuotaError error { get; set; }
    }

    internal sealed class QuotaError
    {
        public string message { get; set; }
    }

    internal sealed class QuotaGroup
    {
        public string id { get; set; }
        public string name { get; set; }
        public QuotaWindow[] windows { get; set; }
    }

    internal sealed class QuotaWindow
    {
        public string label { get; set; }
        public int? minutes { get; set; }
        public bool weekly { get; set; }
        public double? remainingPercent { get; set; }
        public double? remainingAmount { get; set; }
        public string resetAt { get; set; }
        public bool disabled { get; set; }
    }
}
