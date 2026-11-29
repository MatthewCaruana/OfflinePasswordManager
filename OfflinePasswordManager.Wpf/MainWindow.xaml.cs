using System.ComponentModel;
using System.Net.Http;
using System.Security.Cryptography;
using System.IO;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Threading;
using OfflinePasswordManager.Application;
using OfflinePasswordManager.Data;
using OfflinePasswordManager.Domain;
using OfflinePasswordManager.Services;

namespace OfflinePasswordManager.Wpf;

public partial class MainWindow : Window
{
    private static readonly GitHubUpdateChecker UpdateChecker =
        new(new HttpClient { Timeout = TimeSpan.FromSeconds(30) });
    private readonly IVaultService _vaultService;
    private GitHubUpdateChecker.Update? _availableUpdate;
    private CancellationTokenSource? _downloadCancellation;
    private bool _closeAfterDownload;
    private const string ClipboardPrivacyFormat = "ExcludeClipboardContentFromMonitorProcessing";
    private readonly DispatcherTimer _clipboardTimer = new() { Interval = TimeSpan.FromSeconds(30) };
    private uint _passwordClipboardSequence;
    private CredentialEntry? _selected;

    public MainWindow()
    {
        InitializeComponent();
        string path = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "OfflinePasswordManager", "vault.opm");
        _vaultService = new VaultService(new EncryptedFileVaultRepository(path));
        _clipboardTimer.Tick += (_, _) => ClearCopiedPassword();
        ConfigureLogin();
        Loaded += CheckForUpdateOnLoad;
    }

    protected override void OnSourceInitialized(EventArgs e)
    {
        base.OnSourceInitialized(e);

        if (!OperatingSystem.IsWindowsVersionAtLeast(10, 0, 22000) || SystemParameters.HighContrast)
            return;

        const uint captionColor = 35;
        const uint captionTextColor = 36;
        var handle = new WindowInteropHelper(this).Handle;
        SetCaptionColor(handle, captionColor, ((SolidColorBrush)Background).Color);
        SetCaptionColor(handle, captionTextColor, ((SolidColorBrush)Foreground).Color);
    }

    private static void SetCaptionColor(IntPtr handle, uint attribute, Color color)
    {
        uint colorRef = color.R | ((uint)color.G << 8) | ((uint)color.B << 16);
        _ = DwmSetWindowAttribute(handle, attribute, in colorRef, sizeof(uint));
    }

    [DllImport("dwmapi.dll")]
    private static extern int DwmSetWindowAttribute(IntPtr window, uint attribute, in uint value, uint size);

    private async void CheckForUpdateOnLoad(object sender, RoutedEventArgs e)
    {
        Loaded -= CheckForUpdateOnLoad;
        var installedVersion = typeof(MainWindow).Assembly.GetName().Version;
        if (installedVersion is null)
            return;

        var update = await UpdateChecker.FindUpdateAsync(installedVersion);
        if (update is null || !IsLoaded)
            return;

        _availableUpdate = update;
        UpdateMessage.Text = $"Version {update.Version} is available.";
        UpdateBanner.Visibility = Visibility.Visible;
    }

    private async void DownloadUpdate_Click(object sender, RoutedEventArgs e)
    {
        if (_availableUpdate is not { } update || _downloadCancellation is not null)
            return;

        using var cancellation = new CancellationTokenSource(TimeSpan.FromMinutes(10));
        _downloadCancellation = cancellation;
        DownloadUpdateButton.IsEnabled = false;
        UpdateMessage.Text = $"Downloading version {update.Version}…";
        try
        {
            var path = await UpdateChecker.DownloadAsync(update, GetDownloadsFolder(), cancellation.Token);
            UpdateMessage.Text = $"Saved to Downloads as {Path.GetFileName(path)}.";
            UpdateMessage.ToolTip = path;
            DownloadUpdateButton.Content = "Downloaded";
        }
        catch (Exception ex) when (ex is HttpRequestException or IOException or InvalidDataException or
                                   UnauthorizedAccessException or OperationCanceledException)
        {
            UpdateMessage.Text = ex switch
            {
                InvalidDataException => ex.Message,
                OperationCanceledException => "The update download timed out.",
                _ => "Could not save the update. Check your connection and Downloads folder."
            };
            DownloadUpdateButton.IsEnabled = true;
        }
        finally
        {
            _downloadCancellation = null;
            if (_closeAfterDownload)
                Close();
        }
    }

    protected override void OnClosing(CancelEventArgs e)
    {
        base.OnClosing(e);
        if (e.Cancel || _downloadCancellation is null)
            return;

        e.Cancel = true;
        _closeAfterDownload = true;
        _downloadCancellation.Cancel();
    }

    private static string GetDownloadsFolder()
    {
        var downloadsId = new Guid("374DE290-123F-4565-9164-39C4925E467B");
        int result = SHGetKnownFolderPath(in downloadsId, 0, IntPtr.Zero, out var path);
        try
        {
            if (result < 0 || Marshal.PtrToStringUni(path) is not { Length: > 0 } folder)
                throw new IOException("The Windows Downloads folder is unavailable.");

            return folder;
        }
        finally
        {
            Marshal.FreeCoTaskMem(path);
        }
    }

    [DllImport("shell32.dll", ExactSpelling = true)]
    private static extern int SHGetKnownFolderPath(in Guid folderId, uint flags, IntPtr token, out IntPtr path);

    private void ConfigureLogin()
    {
        bool exists = _vaultService.VaultExists;
        WelcomeText.Text = exists ? "Unlock your encrypted local vault" : "Create a new encrypted local vault";
        UnlockButton.Content = exists ? "Unlock" : "Create vault";
        ConfirmLabel.Visibility = ConfirmPasswordBox.Visibility = exists ? Visibility.Collapsed : Visibility.Visible;
        MasterPasswordBox.Focus();
    }

    private async void UnlockButton_Click(object sender, RoutedEventArgs e)
    {
        LoginErrorText.Text = "";
        try
        {
            UnlockButton.IsEnabled = false;
            if (_vaultService.VaultExists) await _vaultService.UnlockAsync(MasterPasswordBox.Password);
            else { if (MasterPasswordBox.Password != ConfirmPasswordBox.Password) throw new ArgumentException("The master passwords do not match."); await _vaultService.CreateAsync(MasterPasswordBox.Password); }
            MasterPasswordBox.Clear(); ConfirmPasswordBox.Clear(); LockedView.Visibility = Visibility.Collapsed; VaultView.Visibility = Visibility.Visible; RefreshEntries(); ClearEditor();
        }
        catch (Exception ex) when (ex is ArgumentException or InvalidMasterPasswordException or IOException or UnauthorizedAccessException) { LoginErrorText.Text = ex.Message; }
        finally { UnlockButton.IsEnabled = true; }
    }

    private void MasterPasswordBox_KeyDown(object sender, KeyEventArgs e) { if (e.Key == Key.Enter && _vaultService.VaultExists) UnlockButton_Click(sender, e); }
    private void SearchBox_TextChanged(object sender, TextChangedEventArgs e) => RefreshEntries();
    private void RefreshEntries(Guid? id = null) { if (!_vaultService.IsUnlocked) return; EntriesList.ItemsSource = _vaultService.GetEntries(SearchBox.Text); if (id.HasValue) EntriesList.SelectedItem = ((IEnumerable<CredentialEntry>)EntriesList.ItemsSource).FirstOrDefault(x => x.Id == id); }
    private void EntriesList_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (EntriesList.SelectedItem is not CredentialEntry entry)
        {
            if (IsPasswordRevealed)
                MaskCredentialPassword(RevealedPasswordBox.Text);

            return;
        }

        _selected = entry;
        TitleBox.Text = entry.Title;
        UsernameBox.Text = entry.Username;
        MaskCredentialPassword(entry.Password);
        WebsiteBox.Text = entry.Website;
        NotesBox.Text = entry.Notes;
    }

    private void NewButton_Click(object sender, RoutedEventArgs e) => ClearEditor();
    private void ClearEditor()
    {
        MaskCredentialPassword(string.Empty);
        EntriesList.SelectedItem = null;
        _selected = null;
        TitleBox.Clear();
        UsernameBox.Clear();
        WebsiteBox.Clear();
        NotesBox.Clear();
        TitleBox.Focus();
    }

    private bool IsPasswordRevealed => RevealedPasswordBox.Visibility == Visibility.Visible;

    private string CredentialPassword => IsPasswordRevealed ? RevealedPasswordBox.Text : MaskedPasswordBox.Password;

    private void MaskCredentialPassword(string password)
    {
        MaskedPasswordBox.Password = password;
        RevealedPasswordBox.Visibility = Visibility.Collapsed;
        RevealedPasswordBox.Clear();
        MaskedPasswordBox.Visibility = Visibility.Visible;
        CredentialPasswordLabel.Target = MaskedPasswordBox;
        PasswordVisibilityButton.Content = "Show";
    }

    private void PasswordVisibilityButton_Click(object sender, RoutedEventArgs e)
    {
        if (IsPasswordRevealed)
        {
            MaskCredentialPassword(RevealedPasswordBox.Text);
            return;
        }

        RevealedPasswordBox.Text = MaskedPasswordBox.Password;
        MaskedPasswordBox.Visibility = Visibility.Collapsed;
        MaskedPasswordBox.Clear();
        RevealedPasswordBox.Visibility = Visibility.Visible;
        CredentialPasswordLabel.Target = RevealedPasswordBox;
        PasswordVisibilityButton.Content = "Hide";
    }

    private async void SaveButton_Click(object sender, RoutedEventArgs e)
    {
        try { var x = _selected?.Copy() ?? new CredentialEntry(); x.Title = TitleBox.Text; x.Username = UsernameBox.Text; x.Password = CredentialPassword; x.Website = WebsiteBox.Text; x.Notes = NotesBox.Text; await _vaultService.SaveEntryAsync(x); RefreshEntries(x.Id); }
        catch (Exception ex) when (ex is ArgumentException or IOException or UnauthorizedAccessException) { MessageBox.Show(this, ex.Message, "Could not save", MessageBoxButton.OK, MessageBoxImage.Warning); }
    }

    private async void DeleteButton_Click(object sender, RoutedEventArgs e) { if (_selected is null || MessageBox.Show(this, $"Delete '{_selected.Title}'?", "Confirm deletion", MessageBoxButton.YesNo, MessageBoxImage.Warning) != MessageBoxResult.Yes) return; await _vaultService.DeleteEntryAsync(_selected.Id); RefreshEntries(); ClearEditor(); }
    private void GenerateButton_Click(object sender, RoutedEventArgs e)
    {
        const string characters = "ABCDEFGHJKLMNPQRSTUVWXYZabcdefghijkmnopqrstuvwxyz23456789!@#$%^&*-_=+";
        string password = string.Create(24, characters, static (span, source) =>
        {
            for (int i = 0; i < span.Length; i++)
                span[i] = source[RandomNumberGenerator.GetInt32(source.Length)];
        });

        MaskCredentialPassword(password);
    }
    private void CopyUsername_Click(object sender, RoutedEventArgs e) => CopyCredential(UsernameBox.Text, false);
    private void CopyPassword_Click(object sender, RoutedEventArgs e) => CopyCredential(CredentialPassword, true);

    private void CopyCredential(string value, bool isPassword)
    {
        if (value.Length == 0)
        {
            ClipboardStatus.Text = isPassword ? "No password to copy." : "No username to copy.";
            return;
        }

        try
        {
            if (isPassword)
            {
                var data = new DataObject();
                data.SetText(value);
                data.SetData(ClipboardPrivacyFormat, new MemoryStream([0]), false);
                Clipboard.SetDataObject(data, true);
                _passwordClipboardSequence = GetClipboardSequenceNumber();
                _clipboardTimer.Stop();
                _clipboardTimer.Start();
                ClipboardStatus.Text = "Password copied for 30 seconds.";
            }
            else
            {
                Clipboard.SetText(value);
                _clipboardTimer.Stop();
                _passwordClipboardSequence = 0;
                ClipboardStatus.Text = "Username copied.";
            }
        }
        catch (ExternalException)
        {
            ClipboardStatus.Text = "Clipboard unavailable. Try again.";
        }
    }

    private void ClearCopiedPassword()
    {
        if (_passwordClipboardSequence == 0)
        {
            _clipboardTimer.Stop();
            return;
        }

        // Hold the clipboard open so another application cannot write between the check and clear.
        if (!OpenClipboard(IntPtr.Zero))
            return;

        try
        {
            if (GetClipboardSequenceNumber() == _passwordClipboardSequence)
            {
                if (!EmptyClipboard())
                    return;
                ClipboardStatus.Text = "Password cleared from clipboard.";
            }
            else
            {
                ClipboardStatus.Text = string.Empty;
            }

            _passwordClipboardSequence = 0;
            _clipboardTimer.Stop();
        }
        finally
        {
            CloseClipboard();
        }
    }

    private void LockButton_Click(object sender, RoutedEventArgs e)
    {
        ClearCopiedPassword();
        ClipboardStatus.Text = string.Empty;
        _vaultService.Lock();
        ClearEditor();
        VaultView.Visibility = Visibility.Collapsed;
        LockedView.Visibility = Visibility.Visible;
        ConfigureLogin();
    }

    protected override void OnClosed(EventArgs e)
    {
        ClearCopiedPassword();
        _clipboardTimer.Stop();
        base.OnClosed(e);
    }

    [DllImport("user32.dll")]
    private static extern uint GetClipboardSequenceNumber();

    [DllImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool OpenClipboard(IntPtr window);

    [DllImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool EmptyClipboard();

    [DllImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool CloseClipboard();
}
