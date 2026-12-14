using System.Windows.Controls;

namespace Streamify.Abstractions
{
    public interface IMainWindowApi
    {
        Button BtnSupportUs { get; }
        string WindowTitle { get; set; }
    }
}

