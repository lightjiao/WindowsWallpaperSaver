# Windows聚焦壁纸下载 (Windows Spotlight Downloader)

使用 C# 和 WPF 开发，目标平台为 Windows x64。开发需要 .NET 11 SDK。首次构建会通过 NuGet 还原依赖。

## Visual Studio 开发

1. 使用支持 .NET 11 的 Visual Studio，安装「.NET 桌面开发」工作负载。
2. 打开 `WindowsSpotlightDownloader.sln`，选择 Debug 配置。
3. 在 `MainWindow.xaml` 修改界面，在 `MainWindow.xaml.cs` 修改壁纸读取、历史记录和保存逻辑。入口为 `Main()`。
4. 按 F5 启动调试，按 Ctrl+F5 运行，按 Shift+F5 停止调试。

## 命令行开发

在项目根目录运行以下 PowerShell 命令。

```powershell
dotnet build WindowsSpotlightDownloader.sln -c Debug
dotnet run --project WindowsSpotlightDownloader.csproj -c Debug
```

运行程序会读取当前用户的壁纸，并更新 `%LOCALAPPDATA%\WindowsSpotlightDownloader` 中的三天历史缓存。

## 发布单文件

```powershell
dotnet publish WindowsSpotlightDownloader.csproj -c Release -o dist
```

分发 `dist\WindowsSpotlightDownloader.exe` 即可。程序自带运行库，启动时会解压依赖以兼容 WPF。普通 Debug 构建不会更新 dist 中的发布版本。
