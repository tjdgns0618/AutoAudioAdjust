using System.Diagnostics;
using System.IO;
using System.Windows;
using System.Windows.Navigation;

namespace AutoAudioAdjust.App;

public partial class NoticesWindow : Window
{
    public NoticesWindow()
    {
        InitializeComponent();
        using var reader = new StreamReader(typeof(NoticesWindow).Assembly.GetManifestResourceStream("AAA.Notices")!);
        Licenses.Text = reader.ReadToEnd();
    }

    private void OpenTerms(object sender, RequestNavigateEventArgs e)
    {
        e.Handled = true;
        try
        {
            Process.Start(new ProcessStartInfo(e.Uri.AbsoluteUri) { UseShellExecute = true });
        }
        catch (System.ComponentModel.Win32Exception)
        {
            MessageBox.Show(this, $"브라우저를 열 수 없습니다.\n{e.Uri}", "AAA");
        }
    }
}
