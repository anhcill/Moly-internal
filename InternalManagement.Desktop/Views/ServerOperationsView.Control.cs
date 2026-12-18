using System.Diagnostics;
using System.IO;
using System.Windows;
using System.Windows.Controls;
using InternalManagement.Desktop.Services;

namespace InternalManagement.Desktop.Views;

public partial class ServerOperationsView
{
    private Guid _actor;
    private ControlSnapshot? _snapshot;
    private ServerPlan? _plan;
    private CancellationTokenSource? _controlRead;
    private bool _sending;

    private void ClearPlan()
    {
        _plan=null;
        Review.Visibility=Visibility.Collapsed;
        ConfirmText.Clear();
        ExecuteControl.IsEnabled=false;
        CommandPreview.Text=Challenge.Text=ReviewTitle.Text=Impact.Text="";
    }

    private void ResetControl()
    {
        _controlRead?.Cancel();
        ClearPlan();
        _snapshot=null;
        PriorBuild.ItemsSource=null;
        ActionPanel.IsEnabled=false;
        ReadState.IsEnabled=!_sending && _row!=null;
        ModeLabel.Text=ServerControl.WritesEnabled
            ? "ĐIỀU KHIỂN THẬT   ·   Các lệnh đã xác nhận sẽ thay đổi Railway"
            : "MÔ PHỎNG   ·   Không gửi lệnh thay đổi lên Railway";
        ActiveVersion.Text="Chọn dịch vụ ở bảng trên, sau đó đọc trạng thái.";
        MaintenanceInfo.Text=CandidateInfo.Text=ControlStatus.Text="";
    }

    private bool Authorized => _allowed && _actor!=Guid.Empty && _session!=null &&
        IsVisible && Tabs.SelectedItem==ControlTab;

    private async void ReadState_Click(object sender,RoutedEventArgs e)
    {
        if(!Authorized || _sending || _row is not ServiceStat row) return;
        ResetControl();
        using var job=_controlRead=CancellationTokenSource.CreateLinkedTokenSource(_session!.Token);
        ReadState.IsEnabled=false;
        ActiveVersion.Text="Đang đối chiếu bản deploy và môi trường…";
        try
        {
            var state=await _reader.ControlState(row,job.Token);
            if(job.IsCancellationRequested || !Authorized || _row!=row) return;
            _snapshot=state;
            ActiveVersion.Text=$"Bản mới nhất   ·   {state.Latest.Caption}   ·   {state.Latest.Id[..8]}";
            ControlStatus.Text="Chọn thao tác để xem trước. Chưa gửi lệnh thay đổi.";
            PriorBuild.ItemsSource=state.Candidates.ToArray();
            PriorBuild.SelectedIndex=-1;
            Prior_Changed(this,null!);
            MaintenanceOn.IsEnabled=state.CanMaintain && state.Maintenance=="0";
            MaintenanceOff.IsEnabled=state.CanMaintain && state.Maintenance=="1";
            MaintenanceInfo.Text=state.CanMaintain ?
                $"Cờ bảo trì: {state.Maintenance switch {"1"=>"bật","0"=>"tắt",_=>"không xác định"}}. Kiểm tra /health để xác minh trạng thái thực tế. Cần deploy mã hỗ trợ trước khi dùng." :
                "Bảo trì chỉ hỗ trợ API Moly Internal và CSCA Moly.";
            ActionPanel.IsEnabled=true;
        }
        catch(OperationCanceledException) { }
        catch(Exception)
        {
            if(!job.IsCancellationRequested) ActiveVersion.Text="Không xác minh được trạng thái. Kiểm tra đăng nhập CLI và quyền đọc dịch vụ.";
        }
        finally
        {
            if(_controlRead==job) { _controlRead=null; ReadState.IsEnabled=_row!=null && !_sending; }
        }
    }

    private void Prior_Changed(object sender,SelectionChangedEventArgs e)
    {
        if(!IsInitialized) return;
        ClearPlan();
        var prior=PriorBuild.SelectedItem as DeployInfo;
        Rollback.IsEnabled=prior!=null;
        CandidateInfo.Text=prior!=null ? $"{prior.Branch}   ·   {prior.Summary}" :
            PriorBuild.Items.Count>0?"Chọn commit trong lịch sử để xem trước rollback.":"Không có commit cũ phù hợp trong 40 bản gần nhất.";
    }

    private void Plan_Click(object sender,RoutedEventArgs e)
    {
        ClearPlan();
        if(!Authorized || _sending || _snapshot==null || !ReferenceEquals(_row,_snapshot.Service) ||
            !Enum.TryParse<ServerAction>((sender as Button)?.Tag as string,out var action)) return;
        try
        {
            var plan=ServerControl.Plan(_snapshot,action,PriorBuild.SelectedItem as DeployInfo);
            _plan=plan;
            ReviewTitle.Text=$"{action}   ·   {plan.Subject}";
            Impact.Text=plan.Impact;
            CommandPreview.Text="railway "+string.Join(" ",plan.Arguments());
            if(action==ServerAction.MaintenanceOn)
                Impact.Text+="\nNếu bị đăng xuất, mở terminal đã đăng nhập Railway và tắt bảo trì bằng lệnh sau.\n"+
                    CommandPreview.Text.Replace("MODE=1","MODE=0");
            Challenge.Text=$"Gõ chính xác trong 3 phút để xác nhận: {plan.Phrase}";
            ExecuteControl.Content=ServerControl.WritesEnabled?"Xác nhận gửi lệnh":"Chạy mô phỏng";
            Review.Visibility=Visibility.Visible;
            ControlStatus.Text="Đang xem trước. Kiểm tra đúng môi trường và dịch vụ.";
            Review.BringIntoView();
            ConfirmText.Focus();
        }
        catch(InvalidOperationException ex){ ControlStatus.Text=ex.Message; }
    }

    private void ConfirmText_Changed(object sender,TextChangedEventArgs e)
    {
        if(IsInitialized) ExecuteControl.IsEnabled=_plan!=null && ConfirmText.Text==_plan.Phrase && Authorized && !_sending;
    }

    private void Discard_Click(object sender,RoutedEventArgs e)
    {
        ClearPlan();
        ControlStatus.Text="Đã hủy bản xem trước.";
    }

    private async void ExecuteControl_Click(object sender,RoutedEventArgs e)
    {
        if(!Authorized || _sending || _plan is not ServerPlan plan || ConfirmText.Text!=plan.Phrase) return;
        var actor=_actor;
        var text=ConfirmText.Text;
        bool Current()=>Authorized && _actor==actor && ReferenceEquals(_plan,plan) && ReferenceEquals(_row,plan.Service);
        if(ServerControl.WritesEnabled && !Confirm($"Thực thi thật {plan.Action} trên {plan.Subject}?\n\n{plan.Impact}")) return;
        if(!Current()) return;
        _sending=true;
        ReadState.IsEnabled=Review.IsEnabled=ActionPanel.IsEnabled=false;
        ControlStatus.Text="Đang xác minh yêu cầu…";
        var message="";
        try
        {
            message=await ServerControl.Execute(plan,actor,text,Current,_reader,_session!.Token);
        }
        catch(OperationCanceledException) { message="Đã ngừng kiểm tra. Xem lại lịch sử trước khi thử lại."; }
        catch(Exception) { message="Chưa xác nhận được kết quả. Kiểm tra thời hạn, trạng thái deploy, nhật ký và quyền CLI."; }
        finally
        {
            _sending=false;
            Review.IsEnabled=true;
            var same=Current();
            ResetControl();
            if(same) ControlStatus.Text=message;
        }
    }

    private void Audit_Click(object sender,RoutedEventArgs e)
    {
        if(!Authorized) return;
        if(!File.Exists(ServerControl.AuditPath)){ControlStatus.Text="Chưa có thao tác trên máy.";return;}
        try
        {
            var info=new ProcessStartInfo(Path.Combine(Environment.SystemDirectory,"notepad.exe")){UseShellExecute=false};
            info.ArgumentList.Add(ServerControl.AuditPath);
            Process.Start(info);
        }
        catch(Exception){ControlStatus.Text="Không mở được nhật ký. "+ServerControl.AuditPath;}
    }
}
