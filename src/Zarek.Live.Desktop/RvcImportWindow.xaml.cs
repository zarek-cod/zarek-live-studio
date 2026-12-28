using System.Globalization;
using System.IO;
using System.Windows;
using Microsoft.Win32;
using Zarek.Live.Infrastructure;

namespace Zarek.Live.Desktop;

public partial class RvcImportWindow : Window
{
    public RvcImportWindow() => InitializeComponent();

    internal string ModelFile => ModelPath.Text.Trim();
    internal string IndexFile => IndexPath.Text.Trim();
    internal RvcImportOptions? Options { get; private set; }

    private void ChooseModel(object sender, RoutedEventArgs e)
    {
        var dialog = new OpenFileDialog { Title = "Elegir modelo RVC", Filter = "Modelo RVC o ZIP|*.pth;*.zip" };
        if (dialog.ShowDialog(this) != true) return;
        ModelPath.Text = dialog.FileName;
        if (string.IsNullOrWhiteSpace(VoiceName.Text))
            VoiceName.Text = Path.GetFileNameWithoutExtension(dialog.FileName);
    }

    private void ChooseIndex(object sender, RoutedEventArgs e)
    {
        var dialog = new OpenFileDialog { Title = "Elegir índice RVC", Filter = "Índice FAISS|*.index" };
        if (dialog.ShowDialog(this) == true) IndexPath.Text = dialog.FileName;
    }

    private void Confirm(object sender, RoutedEventArgs e)
    {
        if (!File.Exists(ModelFile) || IndexFile.Length > 0 && !File.Exists(IndexFile))
        {
            Feedback.Text = "Selecciona el modelo y, si corresponde, su índice local.";
            return;
        }
        if (Authorized.IsChecked != true || string.IsNullOrWhiteSpace(VoiceName.Text) ||
            string.IsNullOrWhiteSpace(VoiceLicense.Text) || string.IsNullOrWhiteSpace(Source.Text) ||
            string.IsNullOrWhiteSpace(Authorization.Text))
        {
            Feedback.Text = "Completa nombre, fuente, licencia y autorización de uso.";
            return;
        }
        var index = IndexRate.Text.Trim();
        double? influence = null;
        if (index.Length > 0)
        {
            if (!Number(index, 1, out var value))
            {
                Feedback.Text = "La influencia del índice debe estar entre 0 y 1.";
                return;
            }
            influence = value;
        }
        if (!Number(Protect.Text, 0.5, out var protect) || !int.TryParse(Speaker.Text, out var speaker) ||
            speaker is < 0 or > 4095)
        {
            Feedback.Text = "Protect admite valores de 0 a 0,5. Elige un número de hablante válido.";
            return;
        }
        Options = new(VoiceName.Text.Trim(), Source.Text.Trim(), VoiceLicense.Text.Trim(), Authorization.Text.Trim(),
            true, ValidateCuda.IsChecked == true, Speaker: speaker, IndexRate: influence, Protect: protect);
        DialogResult = true;
    }

    private static bool Number(string text, double maximum, out double result) =>
        double.TryParse(text.Replace(',', '.'), NumberStyles.AllowDecimalPoint, CultureInfo.InvariantCulture, out result) &&
        result >= 0 && result <= maximum;
}
