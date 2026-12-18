using System.Diagnostics;
using System.IO;
using System.Text.Json;
using System.Text.RegularExpressions;

namespace InternalManagement.Desktop.Services;

internal enum ServerAction { Restart, Redeploy, Rollback, MaintenanceOn, MaintenanceOff }

internal sealed record ControlSnapshot(ServiceStat Service, DeployInfo[] Deploys, string? Maintenance)
{
    public DeployInfo Latest => Deploys[0];
    public bool CanMaintain =>
        (Service.ProjectId=="ac75b4cd-3092-4f04-8924-89f931d40482" && Service.Name=="internal-management-api") ||
        (Service.ProjectId=="3cf689a0-e627-4e5d-a317-ea3d3aade4ed" && Service.Id=="a4977700-8121-46d6-b3f8-67adeca1b61c");
    public IEnumerable<DeployInfo> Candidates => Deploys.Skip(1).Where(d =>
        d.State is "REMOVED" or "SUCCESS" && d.Time < Latest.Time &&
        !string.IsNullOrWhiteSpace(d.Repository) && d.Repository == Latest.Repository &&
        d.FullCommit!=Latest.FullCommit && Regex.IsMatch(d.FullCommit,@"\A[0-9a-fA-F]{40}\z"));
}

internal sealed record ServerPlan(ControlSnapshot Snapshot,ServerAction Action,DeployInfo? Target,DateTimeOffset Created)
{
    public ServiceStat Service => Snapshot.Service;
    public string Subject => $"{Service.Project} / {Service.Env} / {Service.Name}";
    public string Phrase => $"{Action} {Service.Env} {Service.Name} {Service.Id[..8]}";
    public string Impact => Action switch
    {
        ServerAction.Restart => "Khởi động lại bản hiện tại. Kết nối đang mở có thể bị ngắt.",
        ServerAction.Redeploy => "Triển khai lại image hiện tại. Các tác vụ khởi động và migration có thể chạy lại.",
        ServerAction.Rollback => $"Triển khai lại mã nguồn {Target!.FullCommit}. Cấu hình và DB không được hoàn tác. Kiểm tra migration trước khi quay lại.",
        ServerAction.MaintenanceOn => "Đặt MOLY_MAINTENANCE_MODE=1 và kích hoạt deploy. Khi bản mới chạy, API trả 503, đăng nhập và webhook dừng. Cron riêng vẫn chạy. Phải có mã hỗ trợ trong image.",
        _ => "Đặt MOLY_MAINTENANCE_MODE=0 và kích hoạt deploy. Kiểm tra DB trước khi mở API và worker."
    };

    public string[] Arguments()
    {
        string[] scope=["-p",Service.ProjectId,"-e",Service.EnvId,"-s",Service.Id];
        return Action switch
        {
            ServerAction.Restart => ["restart",..scope,"--yes","--json"],
            ServerAction.Redeploy => ["redeploy",..scope,"--yes","--json"],
            ServerAction.Rollback => ["redeploy",..scope,"--commit",Target!.FullCommit,"--yes","--json"],
            ServerAction.MaintenanceOn => ["variable","set",..scope,"MOLY_MAINTENANCE_MODE=1","--json"],
            ServerAction.MaintenanceOff => ["variable","set",..scope,"MOLY_MAINTENANCE_MODE=0","--json"],
            _ => throw new InvalidOperationException()
        };
    }
}

internal sealed partial class RailwayReader
{
    internal async Task<ControlSnapshot> ControlState(ServiceStat row,CancellationToken ct)
    {
        var history=await Deployments(row,ct);
        if(history.Length==0) throw new InvalidOperationException();
        var snapshot=new ControlSnapshot(row,history.OrderByDescending(d=>d.Time).ToArray(),null);
        if(!snapshot.CanMaintain) return snapshot;
        var data=await Read(ct,"variable","list","-p",row.ProjectId,"-e",row.EnvId,"-s",row.Id);
        if(S(data,"RAILWAY_PROJECT_ID")!=row.ProjectId || S(data,"RAILWAY_ENVIRONMENT_ID")!=row.EnvId ||
           S(data,"RAILWAY_SERVICE_ID")!=row.Id) throw new InvalidOperationException();
        return snapshot with { Maintenance=S(data,"MOLY_MAINTENANCE_MODE") switch
            { "" or "0" => "0", "1" => "1", _ => "?" } };
    }
}

internal sealed class ServerControl
{
    // Only a deliberate opt-in on the operator's machine permits a real command.
    internal static bool WritesEnabled => Environment.GetEnvironmentVariable("MOLY_RAILWAY_CONTROL")=="1";
    private static readonly SemaphoreSlim Gate=new(1,1);
    internal static readonly string AuditPath=Path.Combine(Environment.GetFolderPath(
        Environment.SpecialFolder.LocalApplicationData),"MolyServerCenter","operations.jsonl");

    internal static ServerPlan Plan(ControlSnapshot state,ServerAction action,DeployInfo? target=null)
    {
        var row=state.Service;
        if(!new[]{row.ProjectId,row.EnvId,row.Id,state.Latest.Id}.All(id=>Guid.TryParseExact(id,"D",out _)))
            throw new InvalidOperationException("Thiếu ID đích.");
        if(state.Latest.State is not ("SUCCESS" or "FAILED" or "CRASHED" or "SLEEPING"))
            throw new InvalidOperationException("Đang triển khai hoặc trạng thái không phù hợp. Đọc lại trạng thái trước khi thực hiện.");
        if(action==ServerAction.Restart && state.Latest.State is not ("SUCCESS" or "SLEEPING" or "CRASHED"))
            throw new InvalidOperationException("Không có bản phù hợp để khởi động lại.");
        if(action==ServerAction.Rollback && (target==null || !state.Candidates.Contains(target) || state.Maintenance=="1"))
            throw new InvalidOperationException("Chọn commit cũ cùng kho, ngoài thời gian bảo trì.");
        if(action is ServerAction.MaintenanceOn or ServerAction.MaintenanceOff &&
            (!state.CanMaintain || state.Maintenance!=(action==ServerAction.MaintenanceOn?"0":"1")))
            throw new InvalidOperationException("Dịch vụ hoặc trạng thái bảo trì chưa phù hợp.");
        if(action!=ServerAction.Restart && (row.Capacity>0 || row.Name.Contains("postgres",StringComparison.OrdinalIgnoreCase)))
            throw new InvalidOperationException("Không triển khai lại dịch vụ dữ liệu từ màn hình này.");
        return new(state,action,action==ServerAction.Rollback?target:null,DateTimeOffset.UtcNow);
    }

    internal static void Validate(ServerPlan plan,ControlSnapshot fresh,string phrase,bool authorized)
    {
        if(!authorized || !string.Equals(phrase,plan.Phrase,StringComparison.Ordinal))
            throw new UnauthorizedAccessException();
        if(plan.Created<DateTimeOffset.UtcNow.AddMinutes(-3) || fresh.Service!=plan.Service ||
           fresh.Latest.Id!=plan.Snapshot.Latest.Id || fresh.Latest.State!=plan.Snapshot.Latest.State ||
           fresh.Maintenance!=plan.Snapshot.Maintenance)
            throw new InvalidOperationException("Trạng thái đã thay đổi hoặc xác nhận quá hạn.");
        Plan(fresh,plan.Action,plan.Target);
    }

    private static void Audit(ServerPlan plan,Guid actor,string status)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(AuditPath)!);
        File.AppendAllText(AuditPath,JsonSerializer.Serialize(new {
            time=DateTimeOffset.UtcNow, actor, action=plan.Action.ToString(), status,
            plan.Service.ProjectId,plan.Service.EnvId,plan.Service.Id,
            deployment=plan.Snapshot.Latest.Id, target=plan.Target?.FullCommit
        })+Environment.NewLine);
    }

    internal static async Task<string> Execute(ServerPlan plan,Guid actor,string phrase,Func<bool> current,
        RailwayReader reader,CancellationToken ct)
    {
        if(actor==Guid.Empty || !current()) throw new UnauthorizedAccessException();
        if(!WritesEnabled)
        {
            Validate(plan,plan.Snapshot,phrase,true);
            Audit(plan,actor,"simulation");
            return "Đã mô phỏng trên máy. Không gửi lệnh thay đổi tới Railway.";
        }
        if(!await Gate.WaitAsync(0,ct)) return "Một yêu cầu điều khiển đang chạy.";
        try
        {
            var fresh=await reader.ControlState(plan.Service,ct);
            Validate(plan,fresh,phrase,current() && WritesEnabled);
            var start=new ProcessStartInfo(RailwayReader.FindCli()??throw new FileNotFoundException()){
                WorkingDirectory=Environment.GetFolderPath(Environment.SpecialFolder.UserProfile),
                UseShellExecute=false,CreateNoWindow=true,RedirectStandardOutput=true,
                RedirectStandardError=true,RedirectStandardInput=true
            };
            foreach(var key in new[]{"RAILWAY_TOKEN","RAILWAY_API_TOKEN","RAILWAY_PROJECT_ID","RAILWAY_ENVIRONMENT_ID","RAILWAY_SERVICE_ID"})
                start.Environment.Remove(key);
            foreach(var arg in plan.Arguments()) start.ArgumentList.Add(arg);
            Audit(plan,actor,"requested");
            ct.ThrowIfCancellationRequested();
            using var proc=Process.Start(start) ?? throw new InvalidOperationException();
            proc.StandardInput.Close();
            var stdout=proc.StandardOutput.BaseStream.CopyToAsync(Stream.Null);
            var stderr=proc.StandardError.BaseStream.CopyToAsync(Stream.Null);
            using var timeout=new CancellationTokenSource(TimeSpan.FromSeconds(90));
            try { await proc.WaitForExitAsync(timeout.Token); }
            catch(OperationCanceledException)
            {
                if(!proc.HasExited) proc.Kill(true);
                Audit(plan,actor,"timeout");
                return "Chưa rõ kết quả. Kiểm tra Railway trước khi gửi lại.";
            }
            await Task.WhenAll(stdout,stderr);
            Audit(plan,actor,proc.ExitCode==0?"accepted":"unconfirmed");
            return proc.ExitCode==0 ? "CLI đã tiếp nhận. Đọc lại trạng thái và kiểm tra health trước khi kết luận." :
                "CLI không xác nhận thành công. Kiểm tra lịch sử deploy, quyền và phiên đăng nhập.";
        }
        finally { Gate.Release(); }
    }
}
