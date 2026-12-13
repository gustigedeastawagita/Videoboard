using System.Configuration;
using System.Data;
using System.Windows;

namespace Videoboard;

public partial class App : Application
{
    protected override void OnStartup(StartupEventArgs e)
    {
        base.OnStartup(e);

        ShutdownMode = ShutdownMode.OnMainWindowClose;

        var main = new MainWindow(); // membuat satu window

        MainWindow = main; // menetapkan window utama aplikasi
        main.Show(); // menampilkannya
    }
}