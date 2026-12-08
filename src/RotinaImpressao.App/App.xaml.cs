using System.Windows;
using RotinaImpressao.Infrastructure;

namespace RotinaImpressao.App;

public partial class App : Application
{
    protected override void OnStartup(StartupEventArgs e)
    {
        base.OnStartup(e);

        DispatcherUnhandledException += (_, args) =>
        {
            try
            {
                var logger = new ActivityLogger();
                logger.Error("Aplicação", "Exceção UI", "Erro inesperado na interface.", ex: args.Exception);
            }
            catch { }

            MessageBox.Show(
                $"Ocorreu um erro inesperado:\n{args.Exception.Message}",
                "RotinaImpressao",
                MessageBoxButton.OK,
                MessageBoxImage.Error);
            args.Handled = true;
        };

        AppDomain.CurrentDomain.UnhandledException += (_, args) =>
        {
            if (args.ExceptionObject is Exception ex)
            {
                try
                {
                    var logger = new ActivityLogger();
                    logger.Error("Aplicação", "Exceção Crítica", "Erro não tratado.", ex: ex);
                }
                catch { }
            }
        };
    }
}
