using System;
using System.IO;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media.Imaging;
using Microsoft.Win32;
using Windows.System.UserProfile;

namespace WindowsSpotlightDownloader;

public partial class MainWindow : Window
{
    static readonly string Home = GetDataFolder();

    static string GetDataFolder()
    {
        var local = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
        var folder = Path.Combine(local, "WindowsSpotlightDownloader");
        var legacy = Path.Combine(local, "WindowsWallpaperSaver");
        if (!Directory.Exists(folder) && Directory.Exists(legacy))
        {
            try
            {
                Directory.CreateDirectory(folder);
                foreach (var file in Directory.EnumerateFiles(legacy))
                {
                    if (Path.GetFileName(file) == "folder.txt" || Path.GetExtension(file) is ".wall" or ".candidate")
                        File.Copy(file, Path.Combine(folder, Path.GetFileName(file)), false);
                }
            }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException) { return legacy; }
        }
        return folder;
    }
    static readonly string Settings = Path.Combine(Home,"folder.txt");
    static readonly string[] Names = ["锁屏","桌面"];
    static readonly string[] Days = ["今天","昨天","前天"];
    readonly Photo?[] photos = new Photo?[2];
    readonly string[] errors = new string[2];
    int day, selected;
    DateTime today = DateTime.Today;
    string Key(int i) => $"{today.AddDays(-day):yyyy-MM-dd}-{Names[i]}";

    [STAThread]
    public static int Main(string[] args)
    {
        var app = new Application();
        var window = new MainWindow();
        if (args.Contains("--check")) return window.Check();
        return app.Run(window);
    }

    public MainWindow()
    {
        InitializeComponent();
        Folder.Text = Environment.GetFolderPath(Environment.SpecialFolder.MyPictures);
        try { if (File.Exists(Settings)) Folder.Text = File.ReadAllText(Settings); }
        catch (Exception) { /* Keep the default if preferences are unavailable. */ }
        LoadDay();
        var timer = new System.Windows.Threading.DispatcherTimer { Interval = TimeSpan.FromMinutes(1) };
        timer.Tick += (_,_) => { if (today != DateTime.Today) LoadDay(); };
        timer.Start();
    }

    record Photo(byte[] Data, BitmapImage Preview, string Size, string Extension);
    static Photo Decode(byte[] data)
    {
        using var stream = new MemoryStream(data);
        var decoder = BitmapDecoder.Create(stream, BitmapCreateOptions.DelayCreation, BitmapCacheOption.None);
        var frame = decoder.Frames[0];
        int w = frame.PixelWidth, h = frame.PixelHeight;
        var ext = decoder.CodecInfo.FileExtensions.Split(',')[0];
        if (decoder is JpegBitmapDecoder) ext = ".jpg";
        var preview = new BitmapImage();
        preview.BeginInit();
        preview.CacheOption = BitmapCacheOption.OnLoad;
        preview.StreamSource = new MemoryStream(data);
        preview.DecodePixelWidth = Math.Min(w, 1280);
        preview.EndInit();
        preview.Freeze();
        return new(data,preview,$"{w} × {h}",ext);
    }

    static Photo Current(int i)
    {
        if (i == 0)
        {
            using var random = LockScreen.GetImageStream();
            using var source = random.AsStreamForRead();
            using var data = new MemoryStream();
            source.CopyTo(data);
            return Decode(data.ToArray());
        }
        var path = Registry.CurrentUser.OpenSubKey(@"Control Panel\Desktop")?.GetValue("WallPaper") as string;
        if (File.Exists(path))
        {
            try { return Decode(File.ReadAllBytes(path)); }
            catch (Exception) { /* Try the system-rendered wallpaper below. */ }
        }
        return Decode(File.ReadAllBytes(Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData),
            @"Microsoft\Windows\Themes\TranscodedWallpaper")));
    }

    static void Archive(string path, byte[] bytes)
    {
        Directory.CreateDirectory(Home);
        var temp = path + Guid.NewGuid().ToString("N");
        try { File.WriteAllBytes(temp,bytes); File.Move(temp,path,true); }
        finally { File.Delete(temp); }
    }

    void LoadDay()
    {
        today = DateTime.Today;
        DateLabel.Text = today.AddDays(-day).ToString("yyyy-MM-dd");
        for (int i=0;i<2;i++)
        {
            var path = Path.Combine(Home,Key(i)+".wall");
            errors[i] = "";
            photos[i] = null;
            try
            {
                if (day==0)
                {
                    photos[i] = Current(i);
                    Archive(path,photos[i]!.Data);
                }
                else if (File.Exists(path)) photos[i] = Decode(File.ReadAllBytes(path));
            }
            catch (Exception ex) { errors[i] = Names[i]+(photos[i]==null?"读取失败":"历史记录写入失败")+"："+ex.Message; }
            (i==0?LockImage:DeskImage).Source = photos[i]?.Preview;
            (i==0?LockSize:DeskSize).Text = photos[i]?.Size ?? "";
            (i==0?LockHint:DeskHint).Text = photos[i]!=null ? "" : errors[i]==""?"当天暂无记录":"无法读取"+Names[i]+"壁纸";
            (i==0?Lock:Desk).IsEnabled = photos[i]!=null;
        }
        if (photos[selected]==null && photos[1-selected]!=null) selected=1-selected;
        UpdateSelection();
        try
        {
            foreach(var file in Directory.EnumerateFiles(Home,"????-??-??-??.wall"))
            {
                var name = Path.GetFileNameWithoutExtension(file);
                if (name.Length == 13 && Names.Contains(name[11..]) && DateTime.TryParseExact(name[..10],
                    "yyyy-MM-dd",null,System.Globalization.DateTimeStyles.None,out var date) && date < today.AddDays(-2))
                    File.Delete(file);
            }
        }
        catch (Exception) { Status.Text += "  旧缓存清理失败"; }
    }

    void UpdateSelection()
    {
        Lock.IsChecked = selected==0 && photos[0]!=null;
        Desk.IsChecked = selected==1 && photos[1]!=null;
        SaveButton.IsEnabled = photos[selected]!=null;
        SaveButton.Content = SaveButton.IsEnabled ? $"保存{Days[day]}{Names[selected]}原图" : "保存原图";
        Status.Text = errors.FirstOrDefault(x=>x!="") ?? (SaveButton.IsEnabled ?
            "点击图片选择，按原始分辨率保存" : "当天没有记录。打开程序或刷新时会记录当天壁纸。");
    }
    void Day(object sender,RoutedEventArgs e) { day=int.Parse((string)((RadioButton)sender).Tag); LoadDay(); }
    void Pick(object sender,RoutedEventArgs e) { selected=sender==Lock?0:1; UpdateSelection(); }
    void Refresh(object sender,RoutedEventArgs e) => LoadDay();
    void Browse(object sender,RoutedEventArgs e)
    {
        var dialog = new OpenFolderDialog { Title="选择壁纸保存目录" };
        if (Directory.Exists(Folder.Text)) dialog.InitialDirectory=Folder.Text;
        if (dialog.ShowDialog(this)==true) Folder.Text=dialog.FolderName;
    }
    string Export(string folder)
    {
        var photo = photos[selected]!;
        if (!Path.IsPathFullyQualified(folder)) throw new IOException("请输入完整的保存路径");
        Directory.CreateDirectory(folder);
        for (int n=0;;n++)
        {
            var path=Path.Combine(folder,Key(selected)+(n==0?"":$" ({n})")+photo.Extension);
            FileStream dest;
            try { dest = File.Open(path,FileMode.CreateNew,FileAccess.Write); }
            catch (IOException) when (File.Exists(path)) { continue; }
            using (dest) dest.Write(photo.Data);
            return path;
        }
    }
    void Save(object sender,RoutedEventArgs e)
    {
        try
        {
            var folder=Folder.Text.Trim();
            Status.Text="已保存至 "+Export(folder);
            try { File.WriteAllText(Settings,folder); }
            catch (Exception) { Status.Text+="（目录偏好未保存）"; }
        }
        catch (Exception ex) { Status.Text="保存失败："+ex.Message; }
    }
    int Check()
    {
        for (day=2;day>=0;day--)
        {
            LoadDay();
            if (SaveButton.IsEnabled != photos.Any(p=>p!=null)) return 8;
        }
        day=0;
        Opacity=0;
        ShowActivated=false;
        ShowInTaskbar=false;
        Show();
        UpdateLayout();
        if (LockImage.ActualWidth<200) return 16;
        if (DeskImage.ActualWidth<200) return 17;
        if (SaveButton.ActualWidth<100) return 18;
        Hide();
        var folder=Path.Combine(Path.GetTempPath(),Guid.NewGuid().ToString());
        int result=0;
        for (selected=0;selected<2;selected++)
        {
            if (photos[selected] is not Photo photo) { result |= 1<<selected; continue; }
            for(int n=0;n<2;n++)
            {
                var file=Export(folder);
                if (!File.ReadAllBytes(file).SequenceEqual(photo.Data)) result |= 4;
            }
        }
        if (Directory.Exists(folder))
        {
            foreach(var file in Directory.GetFiles(folder)) File.Delete(file);
            Directory.Delete(folder);
        }
        return result;
    }
}
