using System.Diagnostics;
using System.IO;
using System.Text;
using System.Text.Json.Nodes;

namespace InternalManagement.Desktop.Services;

internal sealed record ServiceStat(string ProjectId, string Project, string EnvId, string Env, string Id,
    string Name, string State, string Region, double? Cpu, double? Ram, double? Rx, double? Tx,
    double? Disk, double? Capacity, double? Requests, double? P95, double? Errors, double? ClientErrors,
    double? CpuLimit, double? MemoryLimit)
{
    public string Location => $"{Project}  /  {Env}";
    public string Traffic => $"{Fmt(Rx)} ↓   {Fmt(Tx)} ↑";
    public string Storage => Disk == null ? "—" : $"{Fmt(Disk)} / {Fmt(Capacity)} MB";
    public string Limits => $"Giới hạn CPU {Fmt(CpuLimit)} vCPU  •  RAM {Fmt(MemoryLimit)} MB";
    public bool Warning => Errors > 0 || P95 >= 1000 || State is "FAILED" or "CRASHED" or "REMOVED" ||
        Disk >= Capacity * .85 || Ram >= MemoryLimit * .85 || Cpu >= CpuLimit * .85;
    public string Label => State switch {
        "SUCCESS" => "Đã triển khai", "SLEEPING" => "Đang ngủ", "CRON" => "Theo lịch",
        "FAILED" => "Thất bại", "CRASHED" => "Đã dừng", "REMOVED" => "Đã gỡ", _ => State };
    public string Detail => $"HTTP {Fmt(Requests)}   •   4xx {Fmt(ClientErrors)}   •   5xx {Fmt(Errors)}   •   P95 {Fmt(P95)} ms";
    public static string Fmt(double? n) => n?.ToString("#,0.###") ?? "—";
}

internal sealed record ProjectCost(string Id,string Name,string Workspace,string Period,double? Current,
    double? Previous,double? Forecast,string Breakdown);
internal sealed record RailwayReport(ServiceStat[] Rows,ProjectCost[] Costs,string[] Issues,DateTime Time);

internal sealed partial class RailwayReader
{
    private readonly SemaphoreSlim _slots = new(4);
    private static readonly string Home = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
    internal static string? FindCli() => new[] {
        Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData),
            @"npm\node_modules\@railway\cli\bin\railway.exe"),
        Path.Combine(Home, @".railway\bin\railway.exe"), Path.Combine(Home, @"scoop\shims\railway.exe"),
        Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles), @"Railway\railway.exe")
    }.Concat((Environment.GetEnvironmentVariable("PATH") ?? "")
        .Split(Path.PathSeparator, StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
        .Select(dir => Path.Combine(dir, "railway.exe")))
    .FirstOrDefault(File.Exists);

    // Only invoke read commands. Keep CLI credentials and diagnostic output out of the UI.
    private async Task<JsonNode?> Read(CancellationToken ct, params string[] args)
    {
        var cli = FindCli() ?? throw new FileNotFoundException();
        await _slots.WaitAsync(ct);
        using var process = new Process { StartInfo = new ProcessStartInfo(cli) {
            WorkingDirectory = Home, UseShellExecute = false, CreateNoWindow = true,
            RedirectStandardOutput = true, RedirectStandardError = true,
            RedirectStandardInput = true, StandardOutputEncoding = Encoding.UTF8
        }};
        try
        {
            foreach (var arg in args) process.StartInfo.ArgumentList.Add(arg);
            process.StartInfo.ArgumentList.Add("--json");
            foreach (var key in new[] {"RAILWAY_TOKEN","RAILWAY_API_TOKEN","RAILWAY_PROJECT_ID","RAILWAY_ENVIRONMENT_ID","RAILWAY_SERVICE_ID"})
                process.StartInfo.Environment.Remove(key);
            using var timeout = CancellationTokenSource.CreateLinkedTokenSource(ct);
            timeout.CancelAfter(TimeSpan.FromSeconds(55));
            process.Start();
            process.StandardInput.Close();
            using var kill = timeout.Token.Register(() => {
                try { if (!process.HasExited) process.Kill(true); } catch (SystemException) { }
            });
            var stdout = process.StandardOutput.ReadToEndAsync();
            var stderr = process.StandardError.ReadToEndAsync();
            await process.WaitForExitAsync();
            await Task.WhenAll(stdout, stderr);
            ct.ThrowIfCancellationRequested();
            if (process.ExitCode != 0) return null;
            if (args[0] != "logs") return JsonNode.Parse(await stdout);
            var lines = new JsonArray();
            foreach (var line in (await stdout).Split('\n',StringSplitOptions.RemoveEmptyEntries))
                if (!string.IsNullOrWhiteSpace(line)) lines.Add(JsonNode.Parse(line));
            return lines;
        }
        catch (System.Text.Json.JsonException) { return null; }
        finally { _slots.Release(); }
    }

    private static IEnumerable<JsonObject> Items(JsonNode? list) =>
        list is JsonArray array ? array.OfType<JsonObject>() : [];
    private static IEnumerable<JsonObject> Nodes(JsonNode? parent) =>
        Items(parent?["edges"]).Select(x => x["node"]).OfType<JsonObject>();
    private static string S(JsonNode? node, string key) => node?[key]?.ToString() ?? "";
    private static double? N(JsonNode? node, string key) => node?[key]?.GetValue<double>();

    public async Task<RailwayReport> Load(CancellationToken ct, IProgress<(string Message,ServiceStat[] Rows,ProjectCost Cost)>? progress = null)
    {
        var projects = Items(await Read(ct,"list")).Where(x=>x["deletedAt"]==null).ToArray();
        if (projects.Length == 0) throw new InvalidOperationException();
        var issues = new System.Collections.Concurrent.ConcurrentBag<string>();
        int done = 0;
        var previous = projects.Select(p=>S(p["workspace"],"id")).Distinct().ToDictionary(
            w=>w, w=>Read(ct,"usage","projects","--workspace",w,"--period","previous","--limit","1000"));
        var results = await Task.WhenAll(projects.Select(async p => {
            string id=S(p,"id"), name=S(p,"name"), workspace=S(p["workspace"],"id");
            var costTask = Read(ct,"usage","projects","--workspace",workspace,"--project",id);
            var envs = Nodes(p["environments"]).Where(e=>e["canAccess"]?.GetValue<bool>()!=false);
            var groups = await Task.WhenAll(envs.Select(async e => {
                string eid=S(e,"id"), env=S(e,"name");
                var status = Read(ct,"status","-p",id,"-e",eid);
                var metrics = Read(ct,"metrics","-p",id,"-e",eid,"--all","--since","1h");
                await Task.WhenAll(status,metrics);
                var instance = Nodes(status.Result?["environments"]).FirstOrDefault(n=>S(n,"id")==eid);
                if (instance == null || metrics.Result?["services"] == null) issues.Add($"{name}/{env} (trạng thái hoặc chỉ số)");
                return ParseRows(id,name,eid,env,instance,metrics.Result);
            }));
            var cost = await costTask;
            var prior = await previous[workspace];
            if (cost == null || prior == null) issues.Add(name+" (chi phí)");
            var old = Items(prior?["projects"]).FirstOrDefault(x=>S(x,"id")==id);
            var current = N(cost,"currentUsageDollars");
            var period = cost?["billingPeriod"];
            string range = "—";
            double? forecast = null;
            if (DateTimeOffset.TryParse(S(period,"start"),out var start) && DateTimeOffset.TryParse(S(period,"end"),out var end))
            {
                range = $"{start.LocalDateTime:dd/MM/yy} – {end.LocalDateTime:dd/MM/yy}";
                var elapsed = DateTimeOffset.UtcNow - start;
                if (elapsed.TotalHours >= 24 && elapsed < end-start)
                    forecast = current * (end-start).TotalDays / elapsed.TotalDays;
            }
            var breakdown = string.Join("\n",Items(cost?["services"]).Select(s =>
                $"{S(s,"name")}   {N(s,"totalDollars"):0.0000} USD   ·   CPU {N(s,"cpuDollars"):0.0000}   RAM {N(s,"memoryDollars"):0.0000}   Mạng {N(s,"egressDollars"):0.0000}   Đĩa {N(s,"volumeDollars"):0.0000}   Sao lưu {N(s,"backupDollars"):0.0000}"));
            var rows = groups.SelectMany(x=>x).ToArray();
            var bill = new ProjectCost(id,name,S(p["workspace"],"name"),range,
                current,N(old,"currentUsageDollars"),forecast,breakdown);
            progress?.Report(($"Đã đọc {Interlocked.Increment(ref done)}/{projects.Length} dự án",rows,bill));
            return (Rows: rows, Cost: bill);
        }));
        return new(results.SelectMany(r=>r.Rows).OrderBy(r=>r.Project).ThenBy(r=>r.Env).ToArray(),
            results.Select(r=>r.Cost).OrderByDescending(r=>r.Current).ToArray(),issues.ToArray(),DateTime.Now);
    }

    internal static ServiceStat[] ParseRows(string id,string name,string eid,string env,JsonNode? instance,JsonNode? metrics)
    {
        var services = Nodes(instance?["serviceInstances"]).ToDictionary(n=>S(n,"serviceId"));
        var stats = Items(metrics?["services"]).ToDictionary(n=>S(n,"id"));
        return services.Keys.Union(stats.Keys).Select(key => {
            var service = services.GetValueOrDefault(key);
            var m = stats.GetValueOrDefault(key);
            var deployment = service?["latestDeployment"];
            var state = S(deployment,"status");
            if (state=="SUCCESS" && S(service,"cronSchedule")!="") state="CRON";
            var config = deployment?["meta"]?["serviceManifest"]?["deploy"]?["multiRegionConfig"] as JsonObject;
            var region = config == null ? "—" : string.Join(", ",config.Select(x=>x.Key));
            var volumes = Items(m?["volumes"]).ToArray();
            double? Disk(string field) => volumes.Length==0 ? null : volumes.Sum(v=>N(v,field));
            var http = m?["http"];
            return new ServiceStat(id,name,eid,env,key,S(service,"serviceName") is "" ? S(m,"name") : S(service,"serviceName"),
                state=="" ? "—" : state,region,N(m?["cpu"],"current"),N(m?["memory"],"current_mb"),
                N(m?["network"],"ingress_mb"),N(m?["network"],"egress_mb"),Disk("current_mb"),Disk("limit_mb"),
                N(http,"total"),N(http,"p95_ms"),N(http,"5xx"),N(http,"4xx"),N(m?["cpu"],"limit"),N(m?["memory"],"limit_mb"));
        }).ToArray();
    }

    public async Task<double[][]> History(ServiceStat row,string window,CancellationToken ct)
    {
        var raw = await Read(ct,"metrics","-p",row.ProjectId,"-e",row.EnvId,"-s",row.Id,"--since",window,
            "--raw","--cpu","--memory","--network");
        return new[]{"CPU_USAGE","MEMORY_USAGE_GB","NETWORK_RX_GB","NETWORK_TX_GB"}.Select(key =>
            Items(raw?["measurements"]?[key]).Where(x=>x["value"]!=null)
                .Select(x=>N(x,"value")!.Value * (key=="CPU_USAGE" ? 1 : key=="MEMORY_USAGE_GB" ? 1024 : 1000)).ToArray()).ToArray();
    }
}
