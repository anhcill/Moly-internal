using System.Text.Json.Nodes;
using System.Text.RegularExpressions;

[assembly: System.Runtime.CompilerServices.InternalsVisibleTo("InternalManagement.DesktopTests")]

namespace InternalManagement.Desktop.Services;

internal sealed record DeployInfo(string Id, DateTime Time, string State, string Branch, string Commit, string Summary)
{
    public string FullCommit { get; init; } = "";
    public string Repository { get; init; } = "";
    public string Caption => $"{Time:dd/MM HH:mm}   {State}   {Commit}";
}
internal sealed record ServerLog(DateTime Time,string Level,string Type,string Text);
internal sealed record ServerAlert(string Severity,string Target,string Message);

internal sealed partial class RailwayReader
{
    private static DateTime Local(JsonNode item,string key) =>
        DateTimeOffset.TryParse(S(item,key),out var t) ? t.LocalDateTime : DateTime.MinValue;

    public async Task<DeployInfo[]> Deployments(ServiceStat row,CancellationToken token)
    {
        var data=await Read(token,"deployment","list","-p",row.ProjectId,"-e",row.EnvId,"-s",row.Id,"--limit","40")
            ?? throw new InvalidOperationException();
        return Items(data).Select(d=>{
            var meta=d["meta"];
            var hash=S(meta,"commitHash");
            return new DeployInfo(S(d,"id"),Local(d,"createdAt"),S(d,"status"),Mask(S(meta,"branch")),
                hash[..Math.Min(8,hash.Length)],Mask(S(meta,"commitMessage").Split('\n')[0]))
                { FullCommit=hash, Repository=S(meta,"repo") };
        }).ToArray();
    }

    public async Task<ServerLog[]> Logs(ServiceStat row,int source,string window,string? deployment,CancellationToken token)
    {
        List<string> args=["logs","-p",row.ProjectId,"-e",row.EnvId,"-s",row.Id,"--lines","250","--since",window];
        if (source==1) args.Add("--build");
        if (source==2) args.Add("--http");
        if (source!=2 && Guid.TryParse(deployment,out _)) args.Add(deployment!);
        var data=await Read(token,args.ToArray()) ?? throw new InvalidOperationException();
        return Items(data).Select(ParseLog).OrderByDescending(l=>l.Time).ToArray();
    }

    internal static ServerLog ParseLog(JsonObject line)
    {
        var time=Local(line,"timestamp");
        if (int.TryParse(S(line,"httpStatus"),out int code))
        {
            var path=S(line,"path").Split('?','#')[0];
            path=Regex.Replace(path,@"(?<=/)(?:\d+|[0-9a-f-]{16,}|[^/]*@[^/]*)(?=/|$)",":id",RegexOptions.IgnoreCase);
            path=Regex.Replace(path,@"(?i)(/(?:token|reset|reset-password|verify|invite|webhook|callback)/).*","$1***");
            return new(time,code>=500?"ERROR":code>=400||code==0?"WARN":"INFO","HTTP",
                Mask($"{S(line,"method")} {path}   ·   {code}   ·   {S(line,"totalDuration")} ms"));
        }
        var msg=Mask(S(line,"message"));
        var level=S(line,"level").ToUpperInvariant();
        bool Has(string pattern)=>Regex.IsMatch(msg,pattern,RegexOptions.IgnoreCase);
        if (level is "FATAL" or "CRITICAL" || Has(@"\b(error|exception|failed|fatal|panic|timeout)\b")) level="ERROR";
        else if (level!="ERROR") level=level.StartsWith("WARN",StringComparison.Ordinal)||Has(@"\bwarn(ing)?\b")?"WARN":"INFO";
        var type=Has("cors|origin not allowed")?"CORS":Has("postgres|database|sqlstate|deadlock|npgsql")?"Database":
            Has("timeout|econn|network|socket|dns")?"Mạng":"Ứng dụng";
        return new(time,level,type,msg);
    }

    // Suppress entire lines carrying credentials, bodies or user identifiers; never persist raw output.
    internal static string Mask(string input)
    {
        var line=input[..Math.Min(1200,input.Length)].ReplaceLineEndings(" ");
        if (Regex.IsMatch(line,@"(?i)authorization|cookie|bearer|password|secret|token|api[_-]?key|private[_ -]?key|connectionstring|postgres(ql)?://|@|requestbody|payload|[?&]\w+=|[a-z0-9_+/=-]{32,}|sk-[a-z0-9-]{8,}"))
            return "[Đã ẩn dòng có thể chứa dữ liệu riêng tư]";
        return Regex.Replace(line,@"\b(?:\d{1,3}\.){3}\d{1,3}\b|(?<!\d)\+?\d{9,15}(?!\d)","***");
    }

    public async Task<Uri> DatabaseEndpoint(DatabaseKey key,CancellationToken token)
    {
        var vars=await Read(token,"variable","list","-p",key.Project.ToString(),"-e",key.Environment.ToString(),"-s",key.Service.ToString());
        if (S(vars,"RAILWAY_PROJECT_ID")!=key.Project.ToString() || S(vars,"RAILWAY_ENVIRONMENT_ID")!=key.Environment.ToString() ||
            S(vars,"RAILWAY_SERVICE_ID")!=key.Service.ToString() || !Uri.TryCreate(S(vars,"DATABASE_PUBLIC_URL"),UriKind.Absolute,out var uri)
            || uri.Scheme is not ("postgresql" or "postgres") || !uri.Host.EndsWith(".proxy.rlwy.net",StringComparison.OrdinalIgnoreCase)
            || uri.Port<=0 || !uri.UserInfo.Contains(':') || uri.AbsolutePath.Length<=1)
            throw new InvalidOperationException();
        return uri;
    }
}
