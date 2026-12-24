using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Security.Principal;
using System.Text;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Imaging;

namespace WindowsSpotlightDownloader;

public partial class MainWindow
{
    record Entry(Photo Photo, string Label, bool Rendered=false);
    readonly List<Entry>[] history = [new(),new()];
    static readonly string Themes = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData),
        @"Microsoft\Windows\Themes\TranscodedWallpaperCache");

    static FileInfo[] Files(string directory, string pattern)
    {
        try { return new DirectoryInfo(directory).GetFiles(pattern); }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { return []; }
    }

    static Photo? ReadPhoto(string path)
    {
        try { return Decode(File.ReadAllBytes(path)); }
        catch (Exception) { return null; } // A stale entry must not hide the rest of the day.
    }

    static Photo? DesktopOriginal(FileInfo meta)
    {
        try
        {
            // Windows stores a 20-byte header followed by a UTF-16 source path.
            if (meta.Length is < 24 or > 4096) return null;
            var path=Encoding.Unicode.GetString(File.ReadAllBytes(meta.FullName).AsSpan(20)).Split('\0')[0];
            if (path.Length<3 || !char.IsAsciiLetter(path[0]) || path[1]!=':' || path[2]!='\\'
                || new DriveInfo(path[..3]).DriveType!=DriveType.Fixed) return null;
            var file=new FileInfo(path);
            if (!file.Exists || file.LastWriteTimeUtc>meta.LastWriteTimeUtc.AddSeconds(2)) return null;
            return ReadPhoto(path);
        }
        catch (Exception) { return null; }
    }

    // Compare a small sample because Windows resizes and re-encodes the lock image.
    static bool SameScene(Photo a, Photo b)
    {
        static byte[] Sample(BitmapSource bitmap)
        {
            var scaled=new TransformedBitmap(bitmap,new ScaleTransform(32d/bitmap.PixelWidth,18d/bitmap.PixelHeight));
            var rgb=new FormatConvertedBitmap(scaled,PixelFormats.Bgr24,null,0);
            var pixels=new byte[32*18*3];
            rgb.CopyPixels(pixels,96,0);
            return pixels;
        }
        var x=Sample(a.Preview);
        var y=Sample(b.Preview);
        return x.Zip(y,(l,r)=>Math.Abs(l-r)).Average()<4;
    }

    void AddEntry(int i, Photo photo, string label, bool rendered=false)
    {
        var list=history[i];
        for (int j=0;j<list.Count;j++)
        {
            var old=list[j];
            if (old.Photo.Data.AsSpan().SequenceEqual(photo.Data)) return;
            if ((old.Rendered || rendered) && SameScene(old.Photo,photo))
            {
                if (old.Rendered && !rendered) list[j]=new(photo,old.Label.Replace("缓存","记录"));
                return;
            }
        }
        list.Add(new(photo,label,rendered));
    }

    void WindowsHistory(int i, DateTime date, Photo? current)
    {
        if (i==1)
        {
            var records=Files(Themes,"TranscodedWallpaper_*.meta")
                .Where(f=>f.LastWriteTime<date.AddDays(1)).OrderByDescending(f=>f.LastWriteTime).ToList();
            foreach (var meta in records)
            {
                var time=meta.LastWriteTime;
                bool before=time<date;
                // Only carry the last preceding record across midnight. Avoid stale cache gaps.
                if (before && (time<date.AddHours(-36) || records[0].LastWriteTime==date)) break;
                var original=DesktopOriginal(meta);
                var image=original ?? ReadPhoto(Path.ChangeExtension(meta.FullName,null));
                if (image!=null)
                {
                    var source=original==null ? "系统缓存" : "系统记录";
                    AddEntry(i,image,before ? $"推测沿用 {time:MM/dd HH:mm}" : $"{source} {time:HH:mm}",original==null);
                }
                if (before) break;
            }
        }
        else
        {
            using var identity=WindowsIdentity.GetCurrent();
            var dir=Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.CommonApplicationData),
                @"Microsoft\Windows\SystemData",identity.User!.Value,@"ReadOnly\LockScreen_O");
            foreach (var file in Files(dir,"LockScreen*.jpg").Where(f=>f.LastWriteTime.Date==date)
                         .OrderByDescending(f=>f.LastWriteTime).ThenByDescending(f=>f.Length))
            {
                if (ReadPhoto(file.FullName) is not Photo rendered) continue;
                if (current!=null && SameScene(rendered,current))
                    AddEntry(i,current,$"系统记录 {file.LastWriteTime:HH:mm}");
                else AddEntry(i,rendered,$"系统缓存 {file.LastWriteTime:HH:mm}",true);
            }
        }
    }

    void ReadHistory(int i)
    {
        var list=history[i];
        list.Clear();
        var date=today.AddDays(-day);
        var path=Path.Combine(Home,Key(i)+".wall");
        Photo? current=null;
        if (day==0 || i==0)
        {
            try { current=Current(i); }
            catch (Exception ex) { if (day==0) errors[i]=Names[i]+"读取失败："+ex.Message; }
        }
        if (day==0 && current!=null) AddEntry(i,current,"当前");
        WindowsHistory(i,date,current);
        foreach(var file in Files(Home,Key(i)+"*.wall").OrderByDescending(f=>f.LastWriteTime))
        {
            if (ReadPhoto(file.FullName) is Photo saved)
                AddEntry(i,saved,$"软件记录 {file.LastWriteTime:HH:mm}");
        }
        if (day==0 && current!=null)
        {
            if (File.Exists(path) && !File.ReadAllBytes(path).AsSpan().SequenceEqual(current.Data))
            {
                var previous=Path.Combine(Home,Key(i)+$"-{File.GetLastWriteTime(path):HHmmssfffffff}.wall");
                if (!File.Exists(previous)) File.Copy(path,previous);
            }
            Archive(path,current.Data);
        }
    }

    int CheckHistory()
    {
        var folder=Directory.CreateTempSubdirectory("WallpaperHistoryTest");
        try
        {
            for (day=0;day<=2;day++)
            {
                LoadDay();
                Folder.Text=folder.FullName;
                var boxes=Gallery.Children.OfType<CheckBox>().ToArray();
                if (SaveButton.IsEnabled || Chosen().Length!=0) return 21;
                Save(this,new RoutedEventArgs());
                if (folder.GetFiles().Length!=0) return 22;
                if (boxes.Length!=history.Sum(h=>h.Count)) return 23;
                foreach (var box in boxes) box.IsChecked=true;
                if (boxes.Length>1) boxes[1].IsChecked=false;
                var expected=boxes.Where((_,index)=>index!=1).Select(b=>(Tile)b.DataContext).ToArray();
                if (SaveButton.IsEnabled!=(expected.Length>0)) return 24;
                Save(this,new RoutedEventArgs());
                var files=folder.GetFiles();
                if (files.Length!=expected.Length) return 25;
                foreach (var tile in expected)
                    if (!files.Any(f=>File.ReadAllBytes(f.FullName).AsSpan().SequenceEqual(tile.Photo.Data))) return 26;
                foreach (var file in files) file.Delete();
                Console.WriteLine($"day={day} total={boxes.Length} saved={files.Length}");
            }
            return 0;
        }
        finally
        {
            foreach (var file in folder.GetFiles()) file.Delete();
            folder.Delete();
        }
    }
}
