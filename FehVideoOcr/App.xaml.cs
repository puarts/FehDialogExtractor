using System.IO;
using System.Windows;

namespace FehVideoOcr;

public partial class App : Application
{
    protected override void OnStartup(StartupEventArgs e)
    {
        // SnippingToolOcr loads its model relative to the process working directory.
        Directory.SetCurrentDirectory(AppContext.BaseDirectory);
        base.OnStartup(e);
    }
}
