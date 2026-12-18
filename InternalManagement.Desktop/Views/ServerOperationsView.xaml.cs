using InternalManagement.Desktop.Services;
using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Threading;

namespace InternalManagement.Desktop.Views;

public partial class ServerOperationsView : UserControl
{
    private readonly RailwayReader _reader=new();
    private readonly DispatcherTimer _live=new(){Interval=TimeSpan.FromSeconds(30)};
    private RailwayReport? _report;
    private ServiceStat? _row;
    private DeployInfo? _pin;
    private ServerLog[] _logs=[];
    private CancellationTokenSource? _fetch;
    private bool _changing;

    public ServerOperationsView()
    {
        InitializeComponent();
        ResetControl();
        _live.Tick+=(_,_)=>{ if(_fetch==null && IsVisible && Tabs.SelectedIndex==1) Fetch(); };
        _schedule.Tick+=(_,_)=>RunDaily();
        IsVisibleChanged+=(_,_)=>{if(!IsVisible) StopFeed();};
    }

    private void StopFeed()
    {
        _live.Stop();
        Live.IsChecked=false;
        _fetch?.Cancel();
    }

    internal void Bind(RailwayReport? report,ServiceStat? row)
    {
        if(ReferenceEquals(report,_report) && ReferenceEquals(row,_row)) return;
        _report=report;
        _row=row;
        ResetControl();
        StopFeed();
        _pin=null;
        _logs=[];
        Deploys.ItemsSource=Logs.ItemsSource=null;
        Target.Text=row==null?"Chọn dịch vụ ở bảng trên để xem log và lịch sử.":$"{row.Location}   /   {row.Name}";
        LogSummary.Text=Feed.Text="";
        RefreshDatabases();
        ShowAlerts();
        if(IsVisible && report!=null && Tabs.SelectedIndex is 1 or 2) Fetch();
    }

    private void ShowAlerts()
    {
        var list=new List<ServerAlert>();
        foreach(var row in _report?.Rows ?? [])
        {
            string target=row.Location+" / "+row.Name;
            void Add(string text,string severity="Cảnh báo")=>list.Add(new(severity,target,text));
            if(row.State is "FAILED" or "CRASHED" or "REMOVED") Add("Deploy "+row.State,"Sự cố");
            if(row.Errors>0) Add($"{row.Errors} phản hồi 5xx trên {row.Requests} yêu cầu trong 1 giờ","Sự cố");
            if(row.P95>=1000) Add($"P95 đạt {row.P95:N0} ms");
            if(row.Cpu>=row.CpuLimit*.85) Add("CPU từ 85% giới hạn");
            if(row.Ram>=row.MemoryLimit*.85) Add("RAM từ 85% giới hạn");
            if(row.Disk>=row.Capacity*.85) Add("Ổ đĩa từ 85% dung lượng");
            if(_allowed && IsDatabase(row))
            {
                try
                {
                    var key=DatabaseKey.From(row);
                    var latest=PostgresArchive.List(key).FirstOrDefault();
                    if(latest==null) Add("Chưa có bản sao trong kho Server Center trên máy này.","Nhắc việc");
                    else if(latest.Created.ToUniversalTime()<DateTime.UtcNow.AddDays(-1)) Add("Bản sao cục bộ đã quá 24 giờ.");
                    if(File.Exists(Path.Combine(key.Folder,"failed"))) Add("Sao lưu tự động gặp lỗi.","Sự cố");
                }
                catch(SystemException) {Add("Không đọc được kho cục bộ.");}
            }
        }
        foreach(var issue in _report?.Issues ?? []) list.Add(new("Thiếu số liệu",issue,"Kiểm tra lại quyền và kết nối CLI."));
        Alerts.ItemsSource=list;
        AlertSummary.Text=$"{list.Count} mục trên tất cả dự án   ·   Theo lần tải gần nhất   ·   Cảnh báo tại máy, không gửi ra ngoài";
    }

    private void Tab_Changed(object sender,SelectionChangedEventArgs e)
    {
        if(!IsInitialized || e.OriginalSource!=Tabs || _changing) return;
        ResetControl();
        StopFeed();
        Feed.Text="";
        if(Tabs.SelectedIndex is 1 or 2) Fetch();
        else if(Tabs.SelectedIndex==0) ShowAlerts();
    }

    private void Source_Changed(object sender,SelectionChangedEventArgs e)
    {
        if(!IsInitialized || _changing) return;
        if(sender==SourcePicker) _pin=null;
        _logs=[];
        FilterLogs();
        Fetch();
    }

    private void Live_Click(object sender,RoutedEventArgs e)
    {
        if(Live.IsChecked==true) { _live.Start(); Fetch(); }
        else _live.Stop();
    }

    private void DeployLog_Click(object sender,RoutedEventArgs e)
    {
        if(Deploys.SelectedItem is not DeployInfo deploy) { Feed.Text="Chọn bản deploy."; return; }
        _changing=true;
        _pin=deploy;
        SourcePicker.SelectedIndex=((Button)sender).Tag?.ToString()=="1"?1:0;
        Range.SelectedIndex=2;
        Tabs.SelectedIndex=1;
        _changing=false;
        _logs=[];
        FilterLogs();
        Fetch();
    }

    private void Fetch_Click(object sender,RoutedEventArgs e)=>Fetch();
    private async void Fetch()
    {
        _fetch?.Cancel();
        if(!IsVisible || _row==null || Tabs.SelectedIndex is not (1 or 2)) return;
        using var job=_fetch=new CancellationTokenSource();
        Progress.Visibility=Visibility.Visible;
        Feed.Text="Đang đọc Railway…";
        try
        {
            if(Tabs.SelectedIndex==2)
            {
                var rows=await _reader.Deployments(_row,job.Token);
                if(job.IsCancellationRequested) return;
                Deploys.ItemsSource=rows;
                Deploys.SelectedIndex=0;
                Feed.Text=$"{rows.Length} bản deploy gần nhất   ·   {rows.Count(x=>x.State is "FAILED" or "CRASHED")} lỗi";
            }
            else
            {
                string window=new[]{"1h","24h","7d"}[Range.SelectedIndex];
                var logs=await _reader.Logs(_row,SourcePicker.SelectedIndex,window,_pin?.Id,job.Token);
                if(job.IsCancellationRequested) return;
                _logs=logs;
                FilterLogs();
                Feed.Text=$"Cập nhật {DateTime.Now:HH:mm:ss}   ·   Tối đa 250 dòng. Chọn lại loại log để bỏ ghim bản deploy.";
            }
        }
        catch(OperationCanceledException) { }
        catch(Exception) { if(!job.IsCancellationRequested) Feed.Text="Chưa đọc được dữ liệu mới. Kiểm tra CLI, quyền hoặc thời gian lưu log."; }
        finally
        {
            if(_fetch==job) { _fetch=null; Progress.Visibility=Visibility.Collapsed; }
        }
    }

    private void Search_Changed(object sender,RoutedEventArgs e)
    {
        if(IsInitialized) FilterLogs();
    }

    private void FilterLogs()
    {
        var level=(Level.SelectedItem as ComboBoxItem)?.Content?.ToString();
        var shown=_logs.Where(l=>(Level.SelectedIndex==0 || l.Level==level)
            && (l.Type+" "+l.Text).Contains(Search.Text.Trim(),StringComparison.OrdinalIgnoreCase)).ToArray();
        Logs.ItemsSource=shown;
        LogSummary.Text=$"{shown.Length}/{_logs.Length} dòng   ·   {_logs.Count(l=>l.Level=="ERROR")} lỗi   ·   "+
            (_pin?.Caption ?? (SourcePicker.SelectedIndex==2?"HTTP theo dịch vụ":"Deploy mặc định của Railway"));
    }
}
