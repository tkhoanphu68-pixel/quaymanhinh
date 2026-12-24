using System.Runtime.InteropServices;
using System.Text.Json;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;
using ScreenRecorderLib;
namespace ScreenRec;

public sealed partial class MainWindow : Window
{
    delegate nint SubclassProc(nint h, uint msg, nint w, nint l, nint id, nint data);
    [DllImport("comctl32.dll")] static extern bool SetWindowSubclass(nint h, SubclassProc p, nint id, nint data);
    [DllImport("comctl32.dll")] static extern nint DefSubclassProc(nint h, uint msg, nint w, nint l);
    [DllImport("user32.dll")] static extern bool RegisterHotKey(nint h, int id, uint mods, uint vk);
    [DllImport("user32.dll")] static extern uint GetDpiForWindow(nint h);

    readonly nint hwnd;
    readonly SubclassProc proc;
    readonly string config = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "ScreenRec", "settings.json");
    string folder = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.MyVideos), "ScreenRec");
    List<RecordableWindow> windows = new();
    Recorder rec;
    bool busy;

    public MainWindow()
    {
        InitializeComponent();
        Title = "ScreenRec";
        SystemBackdrop = new DesktopAcrylicBackdrop();          // the same acrylic Windows uses
        ExtendsContentIntoTitleBar = true;                      // native caption buttons
        SetTitleBar(TitleBar);
        hwnd = WinRT.Interop.WindowNative.GetWindowHandle(this);
        double s = GetDpiForWindow(hwnd) / 96.0;
        AppWindow.Resize(new((int)(820 * s), (int)(560 * s)));
        AppWindow.SetIcon(Path.Combine(AppContext.BaseDirectory, "ScreenRec.ico"));
        // pages are declared next to Host, then shown through it (animated)
        Root.Children.Remove(SourcePage); Root.Children.Remove(SettingsPage);
        SourcePage.Visibility = SettingsPage.Visibility = Visibility.Visible;
        proc = (h, m, w, l, id, d) => { if (m == 0x0312) OnRecord(null, null); return DefSubclassProc(h, m, w, l); };
        SetWindowSubclass(hwnd, proc, 1, 0);
        if (!RegisterHotKey(hwnd, 1, 0, 0x78)) Status.Text = "F9 is used by another app";
        Load();
        Folder.Text = "Save to: " + folder;
        Closed += (_, _) => { Save(); try { rec?.Stop(); } catch { } };
    }

    void OnBack(object s, RoutedEventArgs e) { Host.Content = Home; Save(); }
    void OnSource(object s, RoutedEventArgs e) => Host.Content = SourcePage;
    void OnSettings(object s, RoutedEventArgs e) => Host.Content = SettingsPage;
    void OnVideos(object s, RoutedEventArgs e) { Directory.CreateDirectory(folder); System.Diagnostics.Process.Start("explorer.exe", folder); }

    void OnWindows(object s, object e)
    {
        if (Windows.SelectedIndex >= 0) return;
        windows = Recorder.GetWindows().Where(w => !string.IsNullOrWhiteSpace(w.Title)).ToList();
        Windows.ItemsSource = windows.Select(w => w.Title).ToList();
    }

    async void OnBrowse(object s, RoutedEventArgs e)
    {
        var picker = new global::Windows.Storage.Pickers.FolderPicker();
        WinRT.Interop.InitializeWithWindow.Initialize(picker, hwnd);
        picker.FileTypeFilter.Add("*");
        var f = await picker.PickSingleFolderAsync();
        if (f != null) { folder = f.Path; Folder.Text = "Save to: " + folder; Save(); }
    }

    void OnRecord(object s, RoutedEventArgs e)
    {
        if (rec != null) { if (!busy) { busy = true; Status.Text = "Saving..."; rec.Stop(); } return; }
        try
        {
            RecordingSourceBase src = DisplayRecordingSource.MainMonitor;
            if (Source.SelectedIndex == 1)
            {
                if (Windows.SelectedIndex < 0) { Status.Text = "Choose a window in Capture source"; return; }
                src = new WindowRecordingSource(windows[Windows.SelectedIndex].Handle);
            }
            var area = Microsoft.UI.Windowing.DisplayArea.Primary.OuterBounds;
            int h = Res.SelectedIndex switch { 1 => 1080, 2 => 720, 3 => 480, _ => 0 };
            IVideoEncoder enc = Codec.SelectedIndex == 1
                ? new H265VideoEncoder { BitrateMode = H265BitrateControlMode.Quality, EncoderProfile = H265Profile.Main }
                : new H264VideoEncoder { BitrateMode = H264BitrateControlMode.Quality, EncoderProfile = H264Profile.Main };
            rec = Recorder.CreateRecorder(new RecorderOptions
            {
                SourceOptions = new SourceOptions { RecordingSources = { src } },
                OutputOptions = new OutputOptions { RecorderMode = RecorderMode.Video, Stretch = StretchMode.Uniform,
                    OutputFrameSize = h > 0 && h < area.Height ? new ScreenSize(area.Width * h / area.Height / 2 * 2, h) : null },
                AudioOptions = new AudioOptions { IsAudioEnabled = Audio.SelectedIndex != 2, IsOutputDeviceEnabled = Audio.SelectedIndex != 2, IsInputDeviceEnabled = Audio.SelectedIndex == 1 },
                VideoEncoderOptions = new VideoEncoderOptions { Framerate = int.Parse((string)Fps.SelectedItem), Quality = 70, Encoder = enc, IsFixedFramerate = true, IsHardwareEncodingEnabled = true },
                MouseOptions = new MouseOptions { IsMousePointerEnabled = Cursor.IsOn }
            });
            rec.OnRecordingComplete += (_, a) => DispatcherQueue.TryEnqueue(() => Done("Saved: " + a.FilePath));
            rec.OnRecordingFailed += (_, a) => DispatcherQueue.TryEnqueue(() => Done("Error: " + a.Error));
            Directory.CreateDirectory(folder);
            rec.Record(Path.Combine(folder, $"ScreenRec_{DateTime.Now:yyyyMMdd_HHmmss}.mp4"));
            RecTitle.Text = "Stop recording"; Status.Text = "Recording...";
        }
        catch (Exception ex) { Done("Error: " + ex.Message); }
    }

    void Done(string text) { rec?.Dispose(); rec = null; busy = false; RecTitle.Text = "Record screen"; Status.Text = text; }

    record Prefs(int Audio, int Res, int Fps, int Codec, bool Cursor, string Folder);
    void Save()
    {
        try { Directory.CreateDirectory(Path.GetDirectoryName(config)); File.WriteAllText(config, JsonSerializer.Serialize(new Prefs(Audio.SelectedIndex, Res.SelectedIndex, Fps.SelectedIndex, Codec.SelectedIndex, Cursor.IsOn, folder))); } catch { }
    }
    void Load()
    {
        try
        {
            var p = JsonSerializer.Deserialize<Prefs>(File.ReadAllText(config));
            Audio.SelectedIndex = p.Audio; Res.SelectedIndex = p.Res; Fps.SelectedIndex = p.Fps; Codec.SelectedIndex = p.Codec; Cursor.IsOn = p.Cursor; folder = p.Folder;
        }
        catch { }
    }
}
