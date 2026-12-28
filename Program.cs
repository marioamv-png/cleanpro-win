using System;
using System.IO;
using System.Text;
using System.Windows;

namespace LimpiadorTemp
{
    public static class Program
    {
        [STAThread]
        public static int Main(string[] args)
        {
            if (args != null && args.Length > 0 && string.Equals(args[0], "--self-test", StringComparison.OrdinalIgnoreCase))
            {
                string cleanerReport;
                bool cleanerPassed = CleanerEngine.RunSelfTest(out cleanerReport);

                string dupReport;
                bool dupPassed = DuplicateFinderEngine.RunSelfTest(out dupReport);

                bool allPassed = cleanerPassed && dupPassed;
                StringBuilder sb = new StringBuilder();
                sb.AppendLine(allPassed ? "PASS" : "FAIL");
                sb.AppendLine("=== CleanerEngine (" + (cleanerPassed ? "PASS" : "FAIL") + ") ===");
                sb.AppendLine(cleanerReport);
                sb.AppendLine("=== DuplicateFinderEngine (" + (dupPassed ? "PASS" : "FAIL") + ") ===");
                sb.AppendLine(dupReport);

                string reportPath = Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "self-test-result.txt");
                File.WriteAllText(reportPath, sb.ToString());
                return allPassed ? 0 : 1;
            }

            Application app = new Application();
            app.DispatcherUnhandledException += delegate(object sender, System.Windows.Threading.DispatcherUnhandledExceptionEventArgs e)
            {
                MessageBox.Show(
                    "Ocurrió un error inesperado:\n\n" + e.Exception.Message,
                    "Limpiador de Windows",
                    MessageBoxButton.OK,
                    MessageBoxImage.Error);
                e.Handled = true;
            };

            MainWindow window = new MainWindow();
            app.Run(window);
            return 0;
        }
    }
}
