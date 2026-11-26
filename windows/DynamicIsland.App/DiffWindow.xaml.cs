using System.Windows;
using System.Windows.Input;

namespace DynamicIsland.App;

/// <summary>Jendela baca-saja untuk diff penuh dari langkah agen.</summary>
public partial class DiffWindow : Window
{
    public DiffWindow(string title, string diff)
    {
        InitializeComponent();
        Title = $"Dynamic Island · {title}";
        Heading.Text = title;
        DiffText.Text = diff;
        Loaded += (_, _) => DiffText.Focus();
    }

    private void Window_PreviewKeyDown(object sender, KeyEventArgs e)
    {
        if (e.Key != Key.Escape) return;

        Close();
        e.Handled = true;
    }
}
