using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Threading;

namespace Tracker.Desktop;

internal sealed class RecordingWindow : Window
{
    private readonly string libraryRoot;
    private readonly string cachePath;
    private readonly ComboBox rate = new() { Name = "SampleRate", ItemsSource = new[] { 6000, 8000, 11025, 22050, 44100 }, SelectedIndex = 4 };
    private readonly ComboBox bits = new() { Name = "BitDepth", ItemsSource = new[] { 8, 16 }, SelectedIndex = 1 };
    private readonly ComboBox channels = new() { Name = "ChannelCount", ItemsSource = new[] { "Mono (1 channel)", "Stereo (2 channels)" }, SelectedIndex = 1 };
    private readonly Slider position = new() { Name = "PlaybackPosition", Maximum = 1, SmallChange = 0.1, LargeChange = 1 };
    private readonly TextBlock positionLabel = new() { Text = "Playback position" };
    private readonly TextBlock status = new() { Text = "Ready to record.", TextWrapping = TextWrapping.Wrap };
    private readonly Button record = new() { Name = "RecordAudio", Content = "Record" };
    private readonly Button stop = new() { Name = "StopAudio", Content = "Stop" };
    private readonly Button play = new() { Name = "PlayAudio", Content = "Play" };
    private readonly Button use = new() { Name = "UseRecording", Content = "Use recording" };
    private readonly DispatcherTimer timer = new() { Interval = TimeSpan.FromMilliseconds(125) };
    private RecordingCapture? capture;
    private string? capturePath;
    private RecordingClip? clip;
    private RecordingPreview? preview;
    private bool openingInput;
    private bool closed;

    internal bool LibraryChanged { get; private set; }

    internal RecordingWindow(string libraryRoot, string cachePath)
    {
        this.libraryRoot = libraryRoot;
        this.cachePath = cachePath;
        Title = "New recording";
        Width = 560;
        SizeToContent = SizeToContent.Height;
        CanResize = false;
        WindowStartupLocation = WindowStartupLocation.CenterOwner;
        Content = BuildContent();

        record.Click += async (_, _) => await StartAsync();
        stop.Click += (_, _) => Stop();
        play.Click += (_, _) => Play();
        use.Click += async (_, _) => await UseAsync();
        position.ValueChanged += (_, _) => UpdatePosition();
        timer.Tick += (_, _) => UpdateAudio();
        Closed += (_, _) => ReleaseAudio();
        UpdateControls();
    }

    private Control BuildContent()
    {
        var formats = new Grid { ColumnDefinitions = new ColumnDefinitions("*,*,*") };
        var formatLabels = new[] { "Sample rate (Hz)", "Resolution (bits)", "Channels" };
        var formatInputs = new[] { rate, bits, channels };
        for (int i = 0; i < formatInputs.Length; i++)
        {
            ComboBox input = formatInputs[i];
            input.HorizontalAlignment = HorizontalAlignment.Stretch;
            DesktopDialogs.Label(input, formatLabels[i], input.Name);
            var field = new StackPanel
            {
                Margin = new Thickness(i == 0 ? 0 : 10, 0, 0, 0),
                Spacing = 4,
                Children = { new TextBlock { Text = formatLabels[i] }, input }
            };
            Grid.SetColumn(field, i);
            formats.Children.Add(field);
        }

        DesktopDialogs.Label(position, "Playback starting position", position.Name);
        AutomationProperties.SetLiveSetting(status, AutomationLiveSetting.Polite);

        var actions = new Grid { ColumnDefinitions = new ColumnDefinitions("*,*,*,*") };
        var buttons = new[] { record, stop, play, use };
        var keys = new[] { Key.R, Key.T, Key.P, Key.S };
        KeyModifiers modifier = OperatingSystem.IsMacOS() ? KeyModifiers.Meta : KeyModifiers.Control;
        for (int i = 0; i < buttons.Length; i++)
        {
            Button button = buttons[i];
            button.HotKey = new KeyGesture(keys[i], modifier);
            button.HorizontalAlignment = HorizontalAlignment.Stretch;
            button.HorizontalContentAlignment = HorizontalAlignment.Center;
            button.Margin = new Thickness(i == 0 ? 0 : 8, 0, 0, 0);
            ToolTip.SetTip(button, $"{button.Content} ({button.HotKey})");
            DesktopDialogs.Label(button, (string)button.Content!, button.Name);
            Grid.SetColumn(button, i);
            actions.Children.Add(button);
        }

        var close = new Button { Content = "Close", IsCancel = true, HorizontalAlignment = HorizontalAlignment.Right };
        close.Click += (_, _) => Close(LibraryChanged);
        return new StackPanel
        {
            Margin = new Thickness(22),
            Spacing = 14,
            Children = { formats, new StackPanel { Children = { positionLabel, position } }, actions, status, close }
        };
    }

    private async Task StartAsync()
    {
        if (!record.IsEnabled)
            return;

        openingInput = true;
        status.Text = "Opening microphone…";
        UpdateControls();
        string? path = null;
        try
        {
            await RecordingPermission.RequireMicrophoneAsync();
            if (closed)
                return;

            var format = new RecordingFormat((int)rate.SelectedItem!, (int)bits.SelectedItem!, channels.SelectedIndex + 1);
            path = TrackerTemp.NewFile(".wav");
            capture = new RecordingCapture(path, format);
            capturePath = path;
            status.Text = "Recording…";
            timer.Start();
        }
        catch (Exception ex)
        {
            RemoveTemporary(path);
            status.Text = $"Could not start recording. {AudioError(ex)}";
        }
        finally
        {
            openingInput = false;
            if (!closed)
            {
                UpdateControls();
                if (capture != null)
                    stop.Focus();
            }
        }
    }

    private void Stop()
    {
        if (capture != null)
            FinishRecording();
        else if (preview != null)
        {
            try
            {
                ClosePreview();
                status.Text = "Playback stopped.";
            }
            catch (Exception ex)
            {
                status.Text = $"Could not stop playback. {ex.Message}";
            }
        }
    }

    private void FinishRecording(string message = "Recording ready to play or save.")
    {
        if (capture == null)
            return;

        try
        {
            RecordingClip completed = capture.Finish();
            capture.Dispose();
            capturePath = null;
            RemoveTemporary(clip?.Path);
            clip = completed;
            position.Maximum = Math.Max(0.001, clip.Duration.TotalSeconds);
            position.Value = 0;
            status.Text = message;
        }
        catch (Exception ex)
        {
            status.Text = $"Could not finish recording. {ex.Message}";
        }
        finally
        {
            CancelCapture();
            timer.Stop();
            UpdateControls();
        }
    }

    private void Play()
    {
        if (!play.IsEnabled || clip == null)
            return;

        try
        {
            if (position.Value >= clip.Duration.TotalSeconds)
                position.Value = 0;

            preview = new RecordingPreview(clip, TimeSpan.FromSeconds(position.Value));
            status.Text = "Playing…";
            timer.Start();
            UpdateControls();
            stop.Focus();
        }
        catch (Exception ex)
        {
            status.Text = $"Could not play the recording. {AudioError(ex)}";
        }
    }

    private void UpdateAudio()
    {
        if (capture != null)
        {
            positionLabel.Text = $"Recorded {DisplayTime(capture.Duration)}";
            if (capture.Error != null)
                FinishRecording();
            else if (capture.ReachedLimit)
                FinishRecording("The recording reached the WAV size limit. You can play or save the audio received.");
            else if (capture.HasTimedOut)
                FinishRecording("The microphone stopped responding. You can play or save the audio received.");
        }
        else if (preview != null)
        {
            try
            {
                if (preview.IsPlaying && !preview.HasTimedOut)
                    position.Value = Math.Clamp(preview.Position.TotalSeconds, 0, position.Maximum);
                else
                {
                    bool timedOut = preview.IsPlaying;
                    ClosePreview();
                    if (!timedOut)
                        position.Value = 0;
                    status.Text = timedOut ? "The output device stopped responding." : "Playback finished.";
                }
            }
            catch (Exception ex)
            {
                status.Text = $"Could not play the recording. {ex.Message}";
            }
        }
    }

    private void ClosePreview()
    {
        RecordingPreview? current = preview;
        preview = null;
        try { current?.Dispose(); }
        finally
        {
            timer.Stop();
            UpdateControls();
        }
    }

    private async Task UseAsync()
    {
        if (!use.IsEnabled || clip == null)
            return;

        try
        {
            if (preview != null)
                ClosePreview();

            var metadata = new RecordingMetadataWindow(libraryRoot, cachePath, clip) { Icon = Icon };
            bool saved = await metadata.ShowDialog<bool>(this);
            LibraryChanged |= metadata.LibraryChanged;
            if (saved || metadata.IsSaved)
                Close(LibraryChanged);
            else
                status.Text = "Recording ready to play or save.";
        }
        catch (Exception ex)
        {
            status.Text = $"Could not open recording details. {ex.Message}";
        }
    }

    private void UpdateControls()
    {
        bool idle = !openingInput && capture == null && preview == null;
        rate.IsEnabled = bits.IsEnabled = channels.IsEnabled = record.IsEnabled = idle;
        stop.IsEnabled = capture != null || preview != null;
        play.IsEnabled = position.IsEnabled = idle && clip != null;
        use.IsEnabled = !openingInput && capture == null && clip != null;
        UpdatePosition();
    }

    private void UpdatePosition()
    {
        if (capture == null)
        {
            positionLabel.Text = clip == null ? "Playback position" :
                $"Playback position {DisplayTime(TimeSpan.FromSeconds(position.Value))} / {DisplayTime(clip.Duration)}";
        }
    }

    internal static string DisplayTime(TimeSpan value) => value.ToString(@"hh\:mm\:ss\.fff");

    private static string AudioError(Exception error)
    {
        Exception cause = error.GetBaseException();
        if (cause is DllNotFoundException or BadImageFormatException)
        {
            if (OperatingSystem.IsWindows())
                return "The audio library could not load. Check that the Microsoft Visual C++ v14 Redistributable is installed for this system.";

            if (OperatingSystem.IsLinux())
                return "The audio library could not load. The bundled Linux audio library requires glibc 2.34 or later.";

            return "The audio library could not load. Check that you are using the Tracker app for this computer’s processor.";
        }

        return error.Message;
    }

    private void ReleaseAudio()
    {
        closed = true;
        timer.Stop();
        try { preview?.Dispose(); }
        catch (Exception ex) { System.Diagnostics.Trace.TraceWarning(ex.Message); }
        CancelCapture();
        RemoveTemporary(clip?.Path);
    }

    private void CancelCapture()
    {
        try { capture?.Dispose(); }
        catch (Exception ex) { System.Diagnostics.Trace.TraceWarning(ex.Message); }
        capture = null;
        RemoveTemporary(capturePath);
        capturePath = null;
    }

    private static void RemoveTemporary(string? path)
    {
        if (path == null)
            return;

        try { TrackerTemp.RetryAccess(() => File.Delete(path)); }
        catch (IOException ex) { System.Diagnostics.Trace.TraceWarning(ex.Message); }
        catch (UnauthorizedAccessException ex) { System.Diagnostics.Trace.TraceWarning(ex.Message); }
    }
}
