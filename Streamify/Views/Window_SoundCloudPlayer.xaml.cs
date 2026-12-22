using Streamify.Util.General;
using Wpf.Ui.Controls;

namespace Streamify.Views;

/// <summary>The SoundCloud player popped out into its own window. Closing it puts the player back in Streamify; the music keeps going.</summary>
public partial class Window_SoundCloudPlayer : FluentWindow
{
    public Window_SoundCloudPlayer()
    {
        InitializeComponent();
        Loaded += (_, _) => ThemeHandler.ApplyTheme();
    }

    public System.Windows.Controls.Border Slot => Host;
}
