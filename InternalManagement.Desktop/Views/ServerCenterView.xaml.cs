using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Shapes;
using InternalManagement.Desktop.Services;
using static InternalManagement.Desktop.Services.ServiceStat;

namespace InternalManagement.Desktop.Views;

public partial class ServerCenterView : UserControl
{
    private readonly RailwayReader _reader = new();
    private CancellationTokenSource? _load, _history;
    private RailwayReport? _report;
    internal void SetBackupAccess(bool allowed,Guid actor=default)
    {
        Operations.SetAccess(allowed,actor);
        var enabled = allowed && actor != Guid.Empty;
        Providers.SetActor(enabled ? actor : Guid.Empty);
        if (!enabled) ServerTabs.SelectedIndex = 0;
        ProvidersTab.Visibility = enabled ? Visibility.Visible : Visibility.Collapsed;
    }

    public ServerCenterView()
    {
        InitializeComponent();
        IsVisibleChanged += (_,_) => {
            if (IsVisible) Refresh();
            else
            {
                _load?.Cancel();
                _history?.Cancel();
                Operations.Bind(null,null);
                _report = null;
                Project.ItemsSource = ServicesGrid.ItemsSource = CostsGrid.ItemsSource = null;
                Cards.Children.Clear();
                Plots.Children.Clear();
                Status.Text = Notice.Text = Details.Text = Title.Text = Empty.Text = "";
            }
        };
    }

    private void Refresh_Click(object sender, RoutedEventArgs e) => Refresh();

    private async void Refresh()
    {
        if (!IsVisible) return;
        _load?.Cancel();
        using var request = _load = new CancellationTokenSource();
        Busy.Visibility = Visibility.Visible;
        Notice.Text = "";
        Status.Text = "Đang kết nối Railway CLI…";
        try
        {
            var initial = _report == null;
            var report = await _reader.Load(request.Token, new Progress<(string Message,ServiceStat[] Rows,ProjectCost Cost)>(s => {
                if (_load!=request || request.IsCancellationRequested) return;
                Status.Text = s.Message;
                if (!initial) return;
                _report = new([.._report?.Rows ?? [],..s.Rows],[.._report?.Costs ?? [],s.Cost],[],DateTime.Now);
                Render();
            }));
            if (request.IsCancellationRequested) return;
            var selection = Project.SelectedValue as string;
            _report = null;
            Project.ItemsSource = report.Costs.Select(p=>new {p.Id,p.Name})
                .Prepend(new {Id="", Name="Tất cả dự án"}).ToArray();
            Project.SelectedValue = report.Costs.Any(p=>p.Id==selection) ? selection : "";
            _report = report;
            Status.Text = $"{report.Costs.Length} dự án   •   Cập nhật {report.Time:HH:mm:ss dd/MM}";
            if (report.Issues.Length>0) Notice.Text = "Thiếu dữ liệu từ "+string.Join(", ", report.Issues);
            Render();
        }
        catch (OperationCanceledException) { }
        catch (Exception ex)
        {
            if (!request.IsCancellationRequested)
            {
                Status.Text = _report == null ? "Chưa kết nối" : $"Dữ liệu cũ từ {_report.Time:HH:mm dd/MM}";
                Notice.Text = ex is FileNotFoundException ? "Chưa tìm thấy Railway CLI. Cài bằng npm và chạy railway login." :
                    "Không tải được dữ liệu. Kiểm tra mạng, phiên railway login, quyền xem dự án và phiên bản CLI rồi làm mới.";
            }
        }
        finally
        {
            if (_load==request) { _load=null; Busy.Visibility=Visibility.Collapsed; }
        }
    }

    private void Filter_Changed(object sender, RoutedEventArgs e) => Render();
    private void Render()
    {
        if (_report==null) return;
        var id = Project.SelectedValue as string;
        var rows = _report.Rows.Where(x=>string.IsNullOrEmpty(id)||x.ProjectId==id).ToArray();
        var costs = _report.Costs.Where(x=>string.IsNullOrEmpty(id)||x.Id==id).ToArray();
        var shown = rows.Where(x=>Warnings.IsChecked!=true || x.Warning).ToArray();
        var selected = ServicesGrid.SelectedItem as ServiceStat;
        ServicesGrid.ItemsSource=shown;
        ServicesGrid.SelectedItem=shown.FirstOrDefault(x=>x.Id==selected?.Id && x.EnvId==selected.EnvId)
            ?? shown.FirstOrDefault(x=>x.Requests>0) ?? shown.FirstOrDefault();
        Operations.Bind(_report,ServicesGrid.SelectedItem as ServiceStat);
        Empty.Text=shown.Length==0 ? "Không có dịch vụ phù hợp." : "";
        CostsGrid.ItemsSource=costs;
        CostsGrid.SelectedIndex=0;
        Cards.Children.Clear();
        AddCard("Dịch vụ",rows.Length.ToString(),$"{rows.Count(x=>x.Warning)} cảnh báo");
        AddCard("CPU hiện tại",Sum(rows.Select(x=>x.Cpu),"0.####"),"vCPU");
        AddCard("Bộ nhớ",Sum(rows.Select(x=>x.Ram),"N1"),"MB RAM");
        AddCard("Chi phí kỳ này",Sum(costs.Select(x=>x.Current),"N3"),"USD • mọi môi trường");
    }

    private static string Sum(IEnumerable<double?> items,string format)
    {
        var values=items.ToArray();
        if (!values.Any(v=>v.HasValue)) return "—";
        return values.Sum().GetValueOrDefault().ToString(format)+(values.Contains(null) ? " *" : "");
    }

    private void AddCard(string title,string value,string caption)
    {
        var box = new StackPanel();
        box.Children.Add(new TextBlock {Text=title,Style=(Style)FindResource("Muted")});
        box.Children.Add(new TextBlock {Text=value,FontSize=22,FontWeight=FontWeights.Bold,Margin=new Thickness(0,4,0,4)});
        box.Children.Add(new TextBlock {Text=caption,Style=(Style)FindResource("Muted")});
        Cards.Children.Add(new Border {Style=(Style)FindResource("Panel"),Child=box,Margin=new Thickness(4,0,4,12),
            ToolTip="* Tổng một phần do thiếu dữ liệu. Dấu gạch ngang là chưa có số liệu."});
    }

    private async void Detail_Changed(object sender,RoutedEventArgs e)
    {
        _history?.Cancel();
        if (Plots==null) return;
        Operations?.Bind(_report,ServicesGrid.SelectedItem as ServiceStat);
        Plots.Children.Clear();
        Details.Text=Title.Text="";
        if (!IsVisible || Project.SelectedIndex<0 || ServicesGrid.SelectedItem is not ServiceStat row || WindowPicker.SelectedIndex<0) return;
        using var request = _history = new CancellationTokenSource();
        var window = new[]{"1h","6h","1d","7d"}[WindowPicker.SelectedIndex];
        Title.Text=$"{row.Name}   ·   {row.Region}";
        Details.Text=$"{row.Limits}   •   Ổ đĩa {row.Storage}\n1 giờ qua   ·   {row.Detail}";
        Plots.Children.Add(new TextBlock{Text="Đang tải biểu đồ…"});
        try
        {
            var series=await _reader.History(row,window,request.Token);
            if (request.IsCancellationRequested) return;
            Plots.Children.Clear();
            string[] names=["CPU · vCPU","RAM · MB","Mạng vào · MB","Mạng ra · MB"];
            Brush[] colors=[Brushes.DodgerBlue,Brushes.MediumPurple,Brushes.LightSeaGreen,Brushes.DarkOrange];
            for(int i=0;i<4;i++)
            {
                var panel=new StackPanel {Margin=new Thickness(5,0,8,0)};
                var data=series[i];
                var max=data.DefaultIfEmpty().Max();
                panel.Children.Add(new TextBlock {Text=names[i],FontWeight=FontWeights.SemiBold});
                var chart=new Polyline {Stroke=colors[i],StrokeThickness=1.8};
                for(int j=0;j<data.Length;j++)
                    chart.Points.Add(new Point(180d*j/Math.Max(1,data.Length-1),50-47*data[j]/Math.Max(1e-12,max)));
                var canvas=new Canvas {Width=180,Height=54,Children={chart}};
                panel.Children.Add(new Viewbox {Child=canvas,Stretch=Stretch.Fill,Height=60});
                panel.Children.Add(new TextBlock {Style=(Style)FindResource("Muted"),
                    Text=data.Length==0 ? "Chưa có dữ liệu" : $"Đỉnh {Fmt(max)}   ·   TB {Fmt(data.Average())}"});
                Plots.Children.Add(panel);
            }
        }
        catch (OperationCanceledException) { }
        catch (Exception)
        {
            if (!request.IsCancellationRequested) { Plots.Children.Clear(); Plots.Children.Add(new TextBlock {Text="Không tải được biểu đồ."}); }
        }
        finally { if (_history==request) _history=null; }
    }
}
