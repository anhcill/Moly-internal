using InternalManagement.Desktop.Services;
using Microsoft.Win32;
using System.Diagnostics;
using System.IO;
using System.Windows;
using System.Windows.Threading;

namespace InternalManagement.Desktop.Views;

public partial class ServerOperationsView
{
    private sealed record Choice(ServiceStat Row,DatabaseKey Key,string Caption);
    private const string InternalProject="ac75b4cd-3092-4f04-8924-89f931d40482";
    private readonly DispatcherTimer _schedule=new(){Interval=TimeSpan.FromMinutes(15)};
    private bool _allowed,_scheduledJob;
    private CancellationTokenSource? _session;
    private Choice? SelectedDb=>Databases.SelectedItem as Choice;
    private static bool IsDatabase(ServiceStat row)=>row.Name.Contains("postgres",StringComparison.OrdinalIgnoreCase);
    private static string ScheduleFile(DatabaseKey key)=>Path.Combine(key.Folder,"daily");
    private static string FailureFile(DatabaseKey key)=>Path.Combine(key.Folder,"failed");

    internal void SetAccess(bool granted,Guid actor)
    {
        _actor=granted ? actor : Guid.Empty;
        ControlTab.Visibility=_actor!=Guid.Empty ? Visibility.Visible : Visibility.Collapsed;
        if(_actor==Guid.Empty && Tabs.SelectedItem==ControlTab) Tabs.SelectedIndex=0;
        ResetControl();
        if(granted==_allowed) return;
        _allowed=granted;
        DbTab.Visibility=QuickBackup.Visibility=granted?Visibility.Visible:Visibility.Collapsed;
        if(granted)
        {
            _session=new CancellationTokenSource();
            _schedule.Start();
        }
        else
        {
            _schedule.Stop();
            _session?.Cancel();
            _session?.Dispose();
            _session=null;
            if(Tabs.SelectedItem==DbTab) Tabs.SelectedIndex=0;
        }
        RefreshDatabases();
        ShowAlerts();
    }

    private void RefreshDatabases()
    {
        var before=SelectedDb;
        var options=(_report?.Rows??[]).Where(r=>_allowed && IsDatabase(r))
            .Select(r=>new Choice(r,DatabaseKey.From(r),$"{r.Project}  /  {r.Env}  /  {r.Name}")).ToArray();
        Databases.ItemsSource=options;
        Databases.SelectedItem=options.FirstOrDefault(x=>ReferenceEquals(x.Row,_row)) ??
            options.FirstOrDefault(x=>x.Key==before?.Key) ?? options.FirstOrDefault();
        QuickBackup.IsEnabled=options.Any(x=>x.Row.ProjectId==InternalProject && x.Row.Env=="production");
        RefreshList();
    }

    private void Db_Changed(object sender,RoutedEventArgs e)
    {
        if(!IsInitialized) return;
        DbStatus.Text="";
        DatabaseInfo.Text=SelectedDb==null?"Chưa chọn PostgreSQL.":"Kiểm tra DB chỉ đọc thống kê. Bản sao lưu cục bộ chứa dữ liệu nhạy cảm, chưa mã hóa.";
        RefreshList();
    }

    private void RefreshList()
    {
        Archives.ItemsSource=null;
        ArchiveInfo.Text="";
        Daily.IsChecked=false;
        if(!_allowed || SelectedDb is not Choice db) return;
        try
        {
            var files=PostgresArchive.List(db.Key);
            Archives.ItemsSource=files;
            Archives.SelectedIndex=0;
            Daily.IsChecked=File.Exists(ScheduleFile(db.Key));
            ArchiveInfo.Text=$"{files.Length} bản sao trên máy   ·   {db.Caption}"+
                (File.Exists(FailureFile(db.Key))?"   ·   Lần backup tự động gần nhất bị lỗi":"");
        }
        catch(SystemException){ ArchiveInfo.Text="Không đọc được thư mục sao lưu."; }
    }

    private bool Confirm(string question)=>MessageBox.Show(Window.GetWindow(this),question,
        "Trung tâm máy chủ",MessageBoxButton.YesNo,MessageBoxImage.Warning,MessageBoxResult.No)==MessageBoxResult.Yes;

    private void Quick_Click(object sender,RoutedEventArgs e)
    {
        var prod=Databases.Items.OfType<Choice>().SingleOrDefault(x=>x.Row.ProjectId==InternalProject
            && x.Row.Env=="production" && x.Row.Name=="Postgres");
        if(!_allowed || prod==null) return;
        Tabs.SelectedItem=DbTab;
        Databases.SelectedItem=prod;
        Backup_Click(sender,e);
    }

    private async void Execute(Func<Choice,CancellationToken,Task<string>> action)
    {
        if(!_allowed || _session==null || !DbTab.IsEnabled || SelectedDb is not Choice db) return;
        var ct=_session.Token;
        DbTab.IsEnabled=false;
        QuickBackup.IsEnabled=false;
        DbStatus.Text="Đang xử lý "+db.Caption+"…";
        try
        {
            var result=await action(db,ct);
            if(!ct.IsCancellationRequested && SelectedDb?.Key==db.Key)
            {
                DbStatus.Text=result;
                RefreshList();
                ShowAlerts();
            }
        }
        catch(Exception ex)
        {
            if(!ct.IsCancellationRequested) DbStatus.Text=ex switch {
                FileNotFoundException=>"Thiếu file hoặc bộ công cụ PostgreSQL. Kiểm tra pg_dump, pg_restore và psql.",
                InvalidDataException=>"Không xác minh được tính toàn vẹn. Không dùng bản sao này để khôi phục.",
                IOException=>"Lỗi đọc/ghi. Kiểm tra tên file, quyền và dung lượng trống.",
                _=>"Thao tác chưa hoàn tất. Kiểm tra Railway CLI, kết nối PostgreSQL, phiên bản công cụ và quyền truy cập."};
        }
        finally
        {
            DbTab.IsEnabled=true;
            QuickBackup.IsEnabled=_allowed && Databases.Items.OfType<Choice>().Any(x=>x.Row.ProjectId==InternalProject && x.Row.Env=="production");
        }
    }

    private void Inspect_Click(object sender,RoutedEventArgs e)=>Execute(async (db,ct)=>
        await PostgresArchive.Inspect(await _reader.DatabaseEndpoint(db.Key,ct),ct));

    private static string? Destination(Choice db)
    {
        var dialog=new SaveFileDialog {Title="Chọn nơi lưu thêm một bản sao trên máy",
            Filter="PostgreSQL (*.dump)|*.dump",DefaultExt=".dump",AddExtension=true,
            FileName=$"Moly-{db.Key.Project.ToString()[..8]}-{db.Row.Env}-{DateTime.Now:yyyyMMdd-HHmmss}.dump"};
        return dialog.ShowDialog()==true?dialog.FileName:null;
    }

    private void Backup_Click(object sender,RoutedEventArgs e)
    {
        if(!_allowed || SelectedDb is not Choice selected) return;
        if(!Confirm($"Sao lưu {selected.Caption} vào máy này?\n\n{selected.Key.Folder}\n\nFile chứa toàn bộ dữ liệu DB, chưa mã hóa. Sau khi tạo, chọn “Lưu bản sao…” để xuất thêm tới thư mục khác.") ||
            SelectedDb?.Key!=selected.Key) return;
        Execute(async (db,ct)=>{
            string file=await PostgresArchive.Backup(db.Key,await _reader.DatabaseEndpoint(db.Key,ct),ct);
            return $"Đã tạo bản sao và SHA-256 tại {file}";
        });
    }

    private void Folder_Click(object sender,RoutedEventArgs e)
    {
        if(!_allowed || SelectedDb is not Choice db) return;
        try
        {
            Directory.CreateDirectory(db.Key.Folder);
            Process.Start(new ProcessStartInfo(db.Key.Folder){UseShellExecute=true});
        }
        catch(Exception){ DbStatus.Text="Không mở được thư mục."; }
    }

    private void Verify_Click(object sender,RoutedEventArgs e)
    {
        if(Archives.SelectedItem is ArchiveFile file)
            Execute(async (_,ct)=>{await PostgresArchive.Verify(file.Path,ct);return "SHA-256 khớp và pg_restore đọc được toàn bộ bản sao.";});
    }

    private void Export_Click(object sender,RoutedEventArgs e)
    {
        if(Archives.SelectedItem is ArchiveFile file && SelectedDb is Choice db && Destination(db) is string path)
            Execute(async (_,ct)=>{await PostgresArchive.Export(file.Path,path,ct);return "Đã lưu bản sao và SHA-256 tại "+path;});
    }

    private void Restore_Click(object sender,RoutedEventArgs e)
    {
        if(Archives.SelectedItem is ArchiveFile file && Confirm($"Thử khôi phục bản {file.Created:g} vào PostgreSQL tạm tại 127.0.0.1? Chỉ dùng bản sao tin cậy. Dữ liệu tạm sẽ được dọn sau khi thử."))
            Execute((_,ct)=>PostgresArchive.TestRestore(file.Path,ct));
    }

    private void Daily_Click(object sender,RoutedEventArgs e)
    {
        if(!_allowed || SelectedDb is not Choice db) return;
        try
        {
            if(Daily.IsChecked==true)
            {
                if(!Confirm($"Bật lịch cho {db.Caption}? Lần đầu có thể chạy ngay. Mỗi lần lưu một file chưa mã hóa, không tự xóa bản cũ.")) return;
                Directory.CreateDirectory(db.Key.Folder);
                File.WriteAllText(ScheduleFile(db.Key),"daily");
                RunDaily();
            }
            else File.Delete(ScheduleFile(db.Key));
        }
        catch(SystemException) { DbStatus.Text="Không lưu được thiết lập lịch."; }
        finally { RefreshList(); }
    }

    private async void RunDaily()
    {
        if(!_allowed || _scheduledJob || _session==null || !Directory.Exists(PostgresArchive.Root)) return;
        var ct=_session.Token;
        _scheduledJob=true;
        try
        {
            foreach(var marker in Directory.EnumerateFiles(PostgresArchive.Root,"daily",new EnumerationOptions {
                RecurseSubdirectories=true,MaxRecursionDepth=3,AttributesToSkip=FileAttributes.ReparsePoint}))
            {
                var parts=Path.GetRelativePath(PostgresArchive.Root,marker).Split(Path.DirectorySeparatorChar);
                if(parts.Length!=4 || !Guid.TryParse(parts[0],out var project) || !Guid.TryParse(parts[1],out var env)
                    || !Guid.TryParse(parts[2],out var service)) continue;
                var key=new DatabaseKey(project,env,service);
                if(!File.Exists(ScheduleFile(key)) || PostgresArchive.List(key).FirstOrDefault()?.Created.ToUniversalTime()>DateTime.UtcNow.AddHours(-24)) continue;
                try
                {
                    await PostgresArchive.Backup(key,await _reader.DatabaseEndpoint(key,ct),ct);
                    File.Delete(FailureFile(key));
                }
                catch(OperationCanceledException){return;}
                catch(Exception){ File.WriteAllText(FailureFile(key),DateTime.UtcNow.ToString("O")); }
                if(!ct.IsCancellationRequested && IsVisible){ RefreshList(); ShowAlerts(); }
            }
        }
        catch(SystemException){ if(IsVisible && !ct.IsCancellationRequested) DbStatus.Text="Không quét được lịch sao lưu."; }
        finally { _scheduledJob=false; }
    }
}
