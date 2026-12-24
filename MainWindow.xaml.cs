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
    readonly string[] errors = new string[2];
    int day;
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
        Width=Math.Max(MinWidth,Math.Min(Width,SystemParameters.WorkArea.Width-24));
        MaxHeight=Math.Max(MinHeight,Math.Min(810,SystemParameters.WorkArea.Height-24));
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
        Gallery.Children.Clear();
        Scroller.ScrollToTop();
        today = DateTime.Today;
        DateLabel.Text = today.AddDays(-day).ToString("yyyy-MM-dd");
        for (int i=0;i<2;i++)
        {
            errors[i]="";
            try { ReadHistory(i); }
            catch (Exception ex) { errors[i]=Names[i]+"历史记录处理失败："+ex.Message; }
            ShowPhoto(i);
        }
        UpdateSelection();
        try
        {
            foreach(var file in Directory.EnumerateFiles(Home,"????-??-??-??.wall")
                .Concat(Directory.EnumerateFiles(Home,"????-??-??-??-?????????????.wall")))
            {
                var name = Path.GetFileNameWithoutExtension(file);
                if ((name.Length==13 || (name.Length==27 && name[13]=='-' && name[14..].All(char.IsAsciiDigit)))
                    && Names.Contains(name[11..13]) && DateTime.TryParseExact(name[..10],
                    "yyyy-MM-dd",null,System.Globalization.DateTimeStyles.None,out var date) && date < today.AddDays(-2))
                    File.Delete(file);
            }
        }
        catch (Exception) { Status.Text += "  旧缓存清理失败"; }
    }

    record Tile(int Slot, int Number, Photo Photo, string Detail)
    {
        public string Kind => Names[Slot];
        public string Caption => Kind+" · "+Detail;
        public BitmapImage Preview => Photo.Preview;
        public string Size => Photo.Size;
    }

    CheckBox Card(Tile tile)
    {
        var box=new CheckBox { DataContext=tile, ToolTip=tile.Caption };
        System.Windows.Automation.AutomationProperties.SetName(box,tile.Caption);
        box.Checked+=SelectionChanged;
        box.Unchecked+=SelectionChanged;
        return box;
    }

    void ShowPhoto(int i)
    {
        var list=history[i];
        for (int j=0;j<list.Count;j++)
        {
            var entry=list[j];
            var label=entry.Label+(entry.Rendered?" · 缓存图":"");
            Gallery.Children.Add(Card(new Tile(i,j+1,entry.Photo,label)));
        }
    }

    Tile[] Chosen() => Gallery.Children.OfType<CheckBox>().Where(b=>b.IsChecked==true)
        .Select(b=>(Tile)b.DataContext).ToArray();

    void SelectionChanged(object sender,RoutedEventArgs e) => UpdateSelection();

    void UpdateSelection()
    {
        int count=Chosen().Length;
        SaveButton.IsEnabled=count>0;
        SaveButton.Content=count==0 ? "保存所选" : $"保存所选（{count}）";
        Status.Text=errors.FirstOrDefault(x=>!string.IsNullOrEmpty(x)) ??
            (            Gallery.Children.Count==0 ? "当天暂无记录" :
            $"共 {Gallery.Children.Count} 张，已选 {count} 张。点击图片可多选或取消选择。");
    }

    void Day(object sender,RoutedEventArgs e)
    {
        var next=int.Parse((string)((RadioButton)sender).Tag);
        if (next==day) return;
        day=next;
        LoadDay();
    }
    void Refresh(object sender,RoutedEventArgs e) => LoadDay();
    void Browse(object sender,RoutedEventArgs e)
    {
        var dialog = new OpenFolderDialog { Title="选择壁纸保存目录" };
        if (Directory.Exists(Folder.Text)) dialog.InitialDirectory=Folder.Text;
        if (dialog.ShowDialog(this)==true) Folder.Text=dialog.FolderName;
    }
    string Export(string folder,Tile tile)
    {
        var photo = tile.Photo;
        if (!Path.IsPathFullyQualified(folder)) throw new IOException("请输入完整的保存路径");
        Directory.CreateDirectory(folder);
        for (int n=0;;n++)
        {
            var name=Key(tile.Slot);
            if (history[tile.Slot].Count>1) name+=$"-{tile.Number:D2}";
            var path=Path.Combine(folder,name+(n==0?"":$" ({n})")+photo.Extension);
            FileStream dest;
            try { dest = File.Open(path,FileMode.CreateNew,FileAccess.Write); }
            catch (IOException) when (File.Exists(path)) { continue; }
            using (dest) dest.Write(photo.Data);
            return path;
        }
    }
    void Save(object sender,RoutedEventArgs e)
    {
        var chosen=Chosen();
        if (chosen.Length==0) return;
        var folder=Folder.Text.Trim();
        int saved=0;
        string? error=null;
        foreach (var tile in chosen)
        {
            try { Export(folder,tile); saved++; }
            catch (Exception ex) { error=ex.Message; }
        }
        Status.Text=error==null ? $"已保存 {saved} 张至 {folder}" :
            $"已保存 {saved} 张，{chosen.Length-saved} 张失败：{error}";
        if (saved==0 || sender!=SaveButton) return;
        try { File.WriteAllText(Settings,folder); }
        catch (Exception) { Status.Text+="（目录偏好未保存）"; }
    }

    int Check()
    {
        Opacity=0;
        ShowActivated=false;
        ShowInTaskbar=false;
        Show();
        UpdateLayout();
        if (Gallery.Children.Count<2) return 16;
        var sample=((CheckBox)Gallery.Children[0]).DataContext;
        foreach (var (width,count,columns) in new[]{(1164,2,2),(1164,3,3),(1450,4,3),(900,3,2),(680,2,1)})
        {
            Gallery.Children.Clear();
            for (int i=0;i<count;i++) Gallery.Children.Add(new CheckBox { DataContext=sample });
            Width=width;
            UpdateLayout();
            var cards=Gallery.Children.OfType<CheckBox>().ToArray();
            if (cards.Any(b=>b.ActualWidth!=340 || b.ActualHeight!=246)) return 17;
            var first=cards[0].TranslatePoint(new Point(),Scroller);
            var last=cards[columns-1].TranslatePoint(new Point(340,0),Scroller);
            Console.WriteLine($"width={width} count={count} columns={columns} left={first.X} right={Scroller.ViewportWidth-last.X}");
            if (Math.Abs(first.X+last.X-Scroller.ViewportWidth)>2) return 18;
            for (int j=0;j<count;j++)
                if (Math.Abs(cards[j].TranslatePoint(new Point(),Scroller).Y-first.Y-j/columns*262)>1) return 19;
        }
        Hide();
        return CheckHistory();
    }
}
