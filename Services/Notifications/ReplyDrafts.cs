using System.Windows;
using System.Windows.Controls;
using System.Runtime.InteropServices;

namespace Dockhaven.Services.Notifications;

internal static class ReplyDrafts
{
    // A toast can lack a stable chat ID. Keep its draft attached to the exact alert even for duplicate display names.
    private static readonly Dictionary<(string App, long Id, DateTime At), (AppNotification Note, string Text)> Drafts = [];
    private static readonly Dictionary<(string App, long Id, DateTime At), Window> Editors = [];
    internal static IEnumerable<AppNotification> Saved => Drafts.Values.Select(d => d.Note).ToArray();
    private static (string, long, DateTime) Key(AppNotification note) => (note.AppId, note.Id, note.Arrived);
    internal static void Save(AppNotification note, string text)
    {
        if (text.Length == 0) Drafts.Remove(Key(note));
        else Drafts[Key(note)] = (note, text);
    }

    internal static void Open(AppNotification note)
    {
        var key = Key(note);
        if (Editors.TryGetValue(key, out var existing)) { existing.Activate(); return; }
        var app = (App)Application.Current;
        var window = new Window { Title = app.T("Reply · ", "رد · ") + note.Title, Width = 400, SizeToContent = SizeToContent.Height,
            ShowInTaskbar = true, WindowStartupLocation = WindowStartupLocation.CenterScreen, FlowDirection = app.Prefs.Arabic ? FlowDirection.RightToLeft : FlowDirection.LeftToRight };
        var panel = new StackPanel { Margin = new Thickness(14) };
        panel.Children.Add(new TextBlock { Text = note.Title, FontWeight = FontWeights.Bold, TextWrapping = TextWrapping.Wrap });
        var editor = new TextBox { Text = Drafts.GetValueOrDefault(key).Text ?? "", MaxLength = 16000, Height = 92, AcceptsReturn = true, TextWrapping = TextWrapping.Wrap, VerticalScrollBarVisibility = ScrollBarVisibility.Auto };
        editor.TextChanged += (_, _) => Save(note, editor.Text);
        panel.Children.Add(editor);
        var status = new TextBlock { Text = app.T("Your draft stays here for this session. Paste it into the intended chat to send.", "تبقى المسودة هنا خلال هذه الجلسة. الصقها في المحادثة المطلوبة لإرسالها."), TextWrapping = TextWrapping.Wrap };
        panel.Children.Add(status);
        var copy = new Button { Content = app.T("Copy draft", "نسخ المسودة") };
        copy.Click += (_, _) =>
        {
            if (editor.Text.Length == 0) return;
            try { Clipboard.SetText(editor.Text); status.Text = app.T("Draft copied.", "تم نسخ المسودة."); }
            catch (ExternalException) { status.Text = app.T("Clipboard busy. Try again.", "الحافظة مشغولة. أعد المحاولة."); }
        };
        panel.Children.Add(copy);
        var open = new Button { Content = app.T("Open reply in Windows", "فتح الرد في ويندوز") };
        open.Click += async (_, _) =>
        {
            window.Close();
            if (NotificationFeed.Shared.Items.Any(n => Key(n) == key)) await NotificationApps.OpenWindowsReplies(note);
            else NotificationApps.Activate(note);
        };
        panel.Children.Add(open);
        var discard = new Button { Content = app.T("Discard draft", "حذف المسودة") };
        discard.Click += (_, _) => { Save(note, ""); window.Close(); };
        panel.Children.Add(discard);
        window.Content = panel;
        Editors.Add(key, window);
        window.Closed += (_, _) => Editors.Remove(key);
        window.Show();
        editor.Focus();
    }
}
