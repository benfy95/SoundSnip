using System.Windows;
using System.Windows.Media;
using SoundSnip.Services;

namespace SoundSnip.Views;

public enum DialogTone
{
    Info,
    Question,
    Warning,
    Error
}

public partial class ModernDialogWindow : Window
{
    public bool Confirmed { get; private set; }

    private ModernDialogWindow(
        string title,
        string message,
        DialogTone tone,
        string primaryText,
        string? secondaryText,
        bool destructivePrimary)
    {
        InitializeComponent();
        WindowThemeHelper.ApplyDarkTitleBar(this);

        Title = title;
        MessageText.Text = message;
        PrimaryBtn.Content = primaryText;

        if (string.IsNullOrEmpty(secondaryText))
        {
            SecondaryBtn.Visibility = Visibility.Collapsed;
        }
        else
        {
            SecondaryBtn.Content = secondaryText;
            SecondaryBtn.IsCancel = true;
        }

        if (destructivePrimary)
        {
            PrimaryBtn.Background = new SolidColorBrush(System.Windows.Media.Color.FromRgb(200, 42, 52));
            PrimaryBtn.BorderBrush = new SolidColorBrush(System.Windows.Media.Color.FromRgb(239, 68, 68));
        }

        switch (tone)
        {
            case DialogTone.Warning:
                IconBadge.Background = new SolidColorBrush(System.Windows.Media.Color.FromRgb(64, 46, 18));
                IconGlyph.Foreground = new SolidColorBrush(System.Windows.Media.Color.FromRgb(251, 191, 36));
                IconGlyph.Text = "!";
                break;
            case DialogTone.Error:
                IconBadge.Background = new SolidColorBrush(System.Windows.Media.Color.FromRgb(68, 22, 28));
                IconGlyph.Foreground = new SolidColorBrush(System.Windows.Media.Color.FromRgb(248, 113, 113));
                IconGlyph.Text = "✕";
                break;
            case DialogTone.Info:
                IconBadge.Background = new SolidColorBrush(System.Windows.Media.Color.FromRgb(28, 48, 82));
                IconGlyph.Foreground = new SolidColorBrush(System.Windows.Media.Color.FromRgb(96, 165, 250));
                IconGlyph.Text = "i";
                break;
            default:
                IconBadge.Background = new SolidColorBrush(System.Windows.Media.Color.FromRgb(28, 48, 82));
                IconGlyph.Foreground = new SolidColorBrush(System.Windows.Media.Color.FromRgb(96, 165, 250));
                IconGlyph.Text = "?";
                break;
        }
    }

    public static bool Confirm(
        Window? owner,
        string message,
        string title,
        DialogTone tone = DialogTone.Warning,
        bool destructive = true)
    {
        var loc = LocalizationService.Instance;
        var dlg = new ModernDialogWindow(
            title,
            message,
            tone,
            primaryText: loc.T("Yes"),
            secondaryText: loc.T("No"),
            destructivePrimary: destructive);

        AttachOwner(dlg, owner);
        dlg.ShowDialog();
        return dlg.Confirmed;
    }

    public static void Alert(
        Window? owner,
        string message,
        string title,
        DialogTone tone = DialogTone.Warning)
    {
        var loc = LocalizationService.Instance;
        var dlg = new ModernDialogWindow(
            title,
            message,
            tone,
            primaryText: loc.T("OK"),
            secondaryText: null,
            destructivePrimary: false);

        AttachOwner(dlg, owner);
        dlg.ShowDialog();
    }

    private static void AttachOwner(Window dlg, Window? owner)
    {
        if (owner != null && owner.IsVisible)
        {
            dlg.Owner = owner;
            dlg.WindowStartupLocation = WindowStartupLocation.CenterOwner;
        }
        else
        {
            dlg.WindowStartupLocation = WindowStartupLocation.CenterScreen;
        }
    }

    private void Primary_Click(object sender, RoutedEventArgs e)
    {
        Confirmed = true;
        Close();
    }

    private void Secondary_Click(object sender, RoutedEventArgs e)
    {
        Confirmed = false;
        Close();
    }
}
