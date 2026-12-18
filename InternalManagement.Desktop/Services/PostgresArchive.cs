using System.Diagnostics;
using System.IO;
using System.Net;
using System.Net.Sockets;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;

namespace InternalManagement.Desktop.Services;

internal sealed record ArchiveFile(string Path,DateTime Created,string Size,string Checksum,string Restored);
internal sealed record DatabaseKey(Guid Project,Guid Environment,Guid Service)
{
    public static DatabaseKey From(ServiceStat row) => new(Guid.Parse(row.ProjectId),Guid.Parse(row.EnvId),Guid.Parse(row.Id));
    public string Folder => System.IO.Path.Combine(PostgresArchive.Root,Project.ToString(),Environment.ToString(),Service.ToString());
}

internal static class PostgresArchive
{
    internal static readonly string Root=Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),"MolyBackups","ServerCenter");
    private static readonly SemaphoreSlim Gate=new(1,1);
    private static string Tool(string name)
    {
        var programFiles=Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles);
        string[] dirs=[Path.Combine(programFiles,"PostgreSQL","18","bin"),
            Path.Combine(Root,"tools","pgsql","bin"),
            Path.Combine(Root,"..","CSCA-20261217","pgsql","bin"),
            Path.Combine(programFiles,"PostgreSQL","17","bin")];
        return dirs.Select(d=>Path.GetFullPath(Path.Combine(d,name+".exe"))).FirstOrDefault(File.Exists)
            ?? throw new FileNotFoundException();
    }

    private static Dictionary<string,string> Connection(Uri url)
    {
        var parts=url.UserInfo.Split(':',2);
        var database=Uri.UnescapeDataString(url.AbsolutePath.TrimStart('/'));
        if (database.IndexOfAny(['=',':','/','\\','\r','\n'])>=0) throw new InvalidOperationException();
        return new() {["PGHOST"]=url.Host,["PGPORT"]=url.Port.ToString(),["PGUSER"]=Uri.UnescapeDataString(parts[0]),
            ["PGPASSWORD"]=Uri.UnescapeDataString(parts[1]),["PGDATABASE"]=database,["PGSSLMODE"]="require",
            ["PGOPTIONS"]="-c default_transaction_read_only=on -c lock_timeout=10000",["PGAPPNAME"]="Moly-ServerCenter"};
    }

    private static async Task<string> Run(string tool,Dictionary<string,string> env,CancellationToken ct,params string[] args)
    {
        ct.ThrowIfCancellationRequested();
        var start=new ProcessStartInfo(Tool(tool)) {UseShellExecute=false,CreateNoWindow=true,
            RedirectStandardInput=true,RedirectStandardError=true,RedirectStandardOutput=true,StandardOutputEncoding=Encoding.UTF8};
        foreach(var key in start.Environment.Keys.Where(k=>k.StartsWith("PG",StringComparison.OrdinalIgnoreCase)).ToArray())
            start.Environment.Remove(key);
        start.Environment["PGCONNECT_TIMEOUT"]="15";
        start.Environment["PGCLIENTENCODING"]="UTF8";
        foreach(var pair in env) start.Environment[pair.Key]=pair.Value;
        foreach(var arg in args) start.ArgumentList.Add(arg);
        // PostgreSQL inherits pg_ctl's handles. A redirected pipe would remain open until shutdown.
        var launching = tool=="pg_ctl" && args.Contains("start");
        if (launching)
        {
            start.RedirectStandardInput=start.RedirectStandardError=start.RedirectStandardOutput=false;
            start.StandardOutputEncoding=null;
        }
        using var process=Process.Start(start) ?? throw new InvalidOperationException();
        if (!launching) process.StandardInput.Close();
        using var timeout=CancellationTokenSource.CreateLinkedTokenSource(ct);
        timeout.CancelAfter(TimeSpan.FromMinutes(30));
        using var stop=timeout.Token.Register(()=>{try {if(!process.HasExited) process.Kill(true);}catch(SystemException){}});
        var output=launching ? Task.FromResult("") : process.StandardOutput.ReadToEndAsync();
        var error=launching ? Task.FromResult("") : process.StandardError.ReadToEndAsync();
        await process.WaitForExitAsync();
        await Task.WhenAll(output,error);
        ct.ThrowIfCancellationRequested();
        if(process.ExitCode!=0) throw new InvalidOperationException(tool);
        return (await output).Trim();
    }

    internal static Task<string> AiUsage(Uri url, DateTimeOffset now, CancellationToken ct)
    {
        var env = Connection(url);
        env["PGOPTIONS"] += " -c timezone=UTC -c statement_timeout=20000";
        var sql = FormattableString.Invariant($"""
            SELECT coalesce(json_agg(t),'[]'::json) FROM (
              SELECT provider, model, feature, count(*) AS requests, sum(total_tokens) AS tokens,
                     CASE WHEN count(cost_usd)=count(*) THEN sum(cost_usd) END AS cost
              FROM public.ai_token_usage
              WHERE created_at >= TIMESTAMPTZ '{now.UtcDateTime:yyyy-MM}-01 00:00:00+00'
                AND created_at < TIMESTAMPTZ '{now.UtcDateTime:yyyy-MM-dd HH:mm:ss}+00'
              GROUP BY provider, model, feature ORDER BY cost DESC
            ) t
            """);
        return Run("psql",env,ct,"-X","-w","-At","-v","ON_ERROR_STOP=1","-c",sql);
    }

    public static async Task<string> Inspect(Uri url,CancellationToken ct)
    {
        const string sql="""
            SELECT json_build_object(
              'version',current_setting('server_version'),
              'size',pg_size_pretty(pg_database_size(current_database())),
              'tables',count(*),'rows',coalesce(sum(n_live_tup),0),
              'sessions',(SELECT count(*) FROM pg_stat_activity WHERE datname=current_database()),
              'slow',(SELECT count(*) FROM pg_stat_activity WHERE datname=current_database()
                    AND state='active' AND now()-query_start > interval '5 seconds'),
              'blocked',(SELECT count(*) FROM pg_stat_activity WHERE datname=current_database() AND wait_event_type='Lock'))
            FROM pg_stat_user_tables;
            """;
        using var result=JsonDocument.Parse(await Run("psql",Connection(url),ct,"-X","-w","-At","-v","ON_ERROR_STOP=1","-c",sql));
        string Get(string key)=>result.RootElement.GetProperty(key).ToString();
        return $"PostgreSQL {Get("version")}   ·   {Get("size")}   ·   {Get("tables")} bảng   ·   ≈ {Get("rows")} dòng\n"+
            $"{Get("sessions")} kết nối   ·   {Get("slow")} truy vấn trên 5 giây   ·   {Get("blocked")} phiên đợi khóa";
    }

    public static ArchiveFile[] List(DatabaseKey key)
    {
        if(!Directory.Exists(key.Folder)) return [];
        return new DirectoryInfo(key.Folder).GetFiles("*.dump").OrderByDescending(f=>f.CreationTimeUtc)
            .Select(f=>new ArchiveFile(f.FullName,f.CreationTime,$"{f.Length/1048576d:N2} MB",
                File.Exists(f.FullName+".sha256")?"Có SHA-256":"Thiếu SHA-256",
                File.Exists(f.FullName+".tested")?File.GetLastWriteTime(f.FullName+".tested").ToString("dd/MM HH:mm"):"Chưa thử")).ToArray();
    }

    private static async Task<string> Hash(string path,CancellationToken ct)
    {
        await using var file=File.OpenRead(path);
        return Convert.ToHexString(await SHA256.HashDataAsync(file,ct));
    }

    public static async Task Verify(string path,CancellationToken ct)
    {
        if(!File.Exists(path+".sha256") || !string.Equals((await File.ReadAllTextAsync(path+".sha256",ct)).Trim(),
            await Hash(path,ct),StringComparison.OrdinalIgnoreCase)) throw new InvalidDataException();
        await Run("pg_restore",new(),ct,"--file=NUL",path);
    }

    public static async Task Export(string source,string destination,CancellationToken ct)
    {
        await Verify(source,ct);
        if (File.Exists(destination) || File.Exists(destination+".sha256")) throw new IOException();
        var stage=destination+"."+Guid.NewGuid().ToString("N")+".partial";
        try
        {
            await using (var input=File.OpenRead(source))
            await using (var output=new FileStream(stage,FileMode.CreateNew,FileAccess.Write,FileShare.None))
                await input.CopyToAsync(output,ct);
            if (await Hash(stage,ct)!=(await File.ReadAllTextAsync(source+".sha256",ct)).Trim())
                throw new InvalidDataException();
            File.Move(stage,destination);
            File.Copy(source+".sha256",destination+".sha256");
        }
        finally { if(File.Exists(stage)) File.Delete(stage); }
    }

    public static async Task<string> Backup(DatabaseKey key,Uri url,CancellationToken ct)
    {
        await Gate.WaitAsync(ct);
        var path=Path.Combine(key.Folder,$"{DateTime.UtcNow:yyyyMMdd-HHmmss}-{Guid.NewGuid():N}.dump");
        var stage=path+".partial";
        try
        {
            Directory.CreateDirectory(key.Folder);
            await Run("pg_dump",Connection(url),ct,"-w","-Fc","--lock-wait-timeout=10s","-f",stage);
            await Run("pg_restore",new(),ct,"--file=NUL",stage);
            await File.WriteAllTextAsync(path+".sha256",await Hash(stage,ct),ct);
            File.Move(stage,path);
            return path;
        }
        finally
        {
            Gate.Release();
            if(File.Exists(stage)) File.Delete(stage);
        }
    }

    // Only restore locally created, checksum-verified archives. No production URL enters this process.
    public static async Task<string> TestRestore(string path,CancellationToken ct)
    {
        await Verify(path,ct);
        var temp=Path.Combine(Root,"test-"+Guid.NewGuid().ToString("N"));
        var data=Path.Combine(temp,"data");
        var pass=Path.Combine(temp,"pw");
        var env=new Dictionary<string,string> {["PGHOST"]="127.0.0.1",["PGUSER"]="moly_local",
            ["PGDATABASE"]="postgres",["PGPASSWORD"]=Convert.ToHexString(RandomNumberGenerator.GetBytes(32)),
            ["PGSSLMODE"]="disable"};
        using(var listener=new TcpListener(IPAddress.Loopback,0))
        {
            listener.Start();
            env["PGPORT"]=((IPEndPoint)listener.LocalEndpoint).Port.ToString();
        }
        Directory.CreateDirectory(temp);
        try
        {
            await File.WriteAllTextAsync(pass,env["PGPASSWORD"]+"\n",ct);
            await Run("initdb",new(),ct,"-D",data,"--encoding=UTF8","--locale=C","-U","moly_local",
                "--auth=scram-sha-256","--pwfile="+pass,"--no-sync");
            File.Delete(pass);
            ct.ThrowIfCancellationRequested();
            await Run("pg_ctl",new(),CancellationToken.None,"-D",data,"-l",Path.Combine(temp,"local.log"),
                "-o",$"-h 127.0.0.1 -p {env["PGPORT"]}","-w","start");
            await Run("pg_restore",env,ct,"-w","--exit-on-error","--no-owner","--no-privileges",
                "-h","127.0.0.1","-p",env["PGPORT"],"-U","moly_local","-d","postgres",path);
            var tables=await Run("psql",env,ct,"-X","-w","-At","-c","SELECT count(*) FROM pg_stat_user_tables");
            if(!int.TryParse(tables,out int count)) throw new InvalidDataException();
            await File.WriteAllTextAsync(path+".tested",tables,ct);
            return $"Khôi phục thử thành công với {count} bảng trên máy này.";
        }
        finally
        {
            if(File.Exists(Path.Combine(data,"postmaster.pid")))
                await Run("pg_ctl",new(),CancellationToken.None,"-D",data,"-m","fast","-w","stop");
            if(!File.Exists(Path.Combine(data,"postmaster.pid"))) Directory.Delete(temp,true);
        }
    }
}
