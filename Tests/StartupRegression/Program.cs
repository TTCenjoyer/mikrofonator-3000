using System.Windows;
using System.Windows.Controls;
using System.Windows.Data;
using FiltrMikrofonu;

internal static class Program
{
    [STAThread]
    private static void Main()
    {
        // Construct the real compiled XAML without showing windows or starting audio.
        // Do not Close(): closing the main window would save the user's preferences.
        var application = new App();
        application.InitializeComponent();
        var main = new MainWindow();
        var storage = (Grid)main.FindName("FilterPanelStorage");
        var panel = (FrameworkElement)main.FindName("AecPanel");
        storage.Children.Remove(panel);
        var popup = new Window { Content = panel };
        popup.Measure(new Size(430, 850));
        foreach (string key in new[] { "EffectValue", "EffectTitle" })
            if (panel.TryFindResource(key) is not Style) throw new Exception("Missing shared style: " + key);
        var slider = (Slider)main.FindName("AecDelaySlider");
        slider.Value = 731;
        var field = FindTextBox(panel);
        var binding = BindingOperations.GetBindingExpression(field, TextBox.TextProperty)
            ?? throw new Exception("Delay input lost binding");
        binding.UpdateTarget();
        if (field.Text != "731") throw new Exception("Delay input did not follow slider");
        field.Text = "482"; binding.UpdateSource();
        if (slider.Value != 482) throw new Exception("Typed delay did not reach slider");
        Console.WriteLine("PASS: compiled main XAML loads; Anty-echo panel keeps shared styles in its own window; precise delay binding works both ways. No windows shown, no microphone started, no preferences saved.");
    }
    private static TextBox FindTextBox(FrameworkElement node)
    {
        if (node is TextBox box) return box;
        foreach (object child in LogicalTreeHelper.GetChildren(node))
            if (child is FrameworkElement element)
                try { return FindTextBox(element); } catch (KeyNotFoundException) { }
        throw new KeyNotFoundException("Delay field not found");
    }
}
