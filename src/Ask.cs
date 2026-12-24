using System.Windows;

namespace SmartClipboard
{
    /// <summary>
    /// Spørgsmål, der altid kan ses. Hurtigvisningen ligger over alle vinduer og lukker, når den mister fokus.
    /// Uden ejer kunne en meddelelse derfor havne bag den. Her får den sit eget usynlige vindue forrest.
    /// </summary>
    public static class Ask
    {
        public static MessageBoxResult Box(Window owner, string text, string title, MessageBoxButton buttons, MessageBoxResult standard)
        {
            if (owner != null) return MessageBox.Show(owner, text, title, buttons, MessageBoxImage.Warning, standard);
            var w = new Window { Width = 1, Height = 1, WindowStyle = WindowStyle.None, ResizeMode = ResizeMode.NoResize, AllowsTransparency = true, Opacity = 0, ShowInTaskbar = false, Topmost = true, WindowStartupLocation = WindowStartupLocation.CenterScreen };
            w.Show(); w.Activate();
            try { return MessageBox.Show(w, text, title, buttons, MessageBoxImage.Warning, standard); }
            finally { w.Close(); }
        }
    }
}
