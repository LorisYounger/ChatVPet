using LinePutScript.Localization.WPF;
using Panuon.WPF.UI;
using System.Windows.Media;

namespace VPet.Plugin.ChatVPet.TodoRecordpad;

public partial class TodoImageWindow : WindowX
{
    public TodoImageWindow(ImageSource source, string? title)
    {
        InitializeComponent();
        TodoUiHelper.ApplyLiveTheme(this);
        Title = string.IsNullOrWhiteSpace(title) ? "TODO 附图".Translate() : title;
        imgPreview.Source = source;
    }
}
