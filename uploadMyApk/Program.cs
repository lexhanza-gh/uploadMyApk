using System;
using System.Diagnostics;
using System.Drawing;
using System.IO;
using System.Net.Http;
using System.Threading.Tasks;
using System.Windows.Forms;
using HtmlAgilityPack;

namespace AutoCmdRunner
{
    static class Program
    {
        [STAThread]
        static void Main()
        {
            Application.EnableVisualStyles();
            Application.SetCompatibleTextRenderingDefault(false);
            
            // Запускаем приложение с кастомным контекстом без главного окна
            Application.Run(new TrayApplicationContext());
        }
    }

    public class TrayApplicationContext : ApplicationContext
    {
        // Константа с путем к вашему локальному .cmd файлу (укажите свой актуальный путь)
        private const string LOCAL_CMD_PATH = @"C:\Scripts\process.cmd";
        private const string XPATH = "//a[contains(@href, '.zip') or contains(@href, '.json') or contains(@href, '.txt') or contains(@href, '.xml')]";
        private const string DEFAULT_FILENAME = @"downloaded_data.dmp";

        private readonly NotifyIcon _trayIcon;
        private readonly ToolStripMenuItem _startMenuItem;
        private bool _isBusy = false;

        public TrayApplicationContext()
        {
            // Создаем пункты контекстного меню
            _startMenuItem = new ToolStripMenuItem("Начать загрузку", null, OnStartDownloadClick);
            var exitMenuItem = new ToolStripMenuItem("Выход", null, OnExitClick);

            var contextMenu = new ContextMenuStrip();
            contextMenu.Items.Add(_startMenuItem);
            contextMenu.Items.Add(new ToolStripSeparator());
            contextMenu.Items.Add(exitMenuItem);

            // Настраиваем иконку в трее
            _trayIcon = new NotifyIcon
            {
                // Используем стандартную системную иконку, чтобы не привязываться к внешним .ico файлам
                Icon = SystemIcons.Application,
                ContextMenuStrip = contextMenu,
                Text = "AutoCmdRunner — Готов к работе",
                Visible = true
            };
        }

        private async void OnStartDownloadClick(object sender, EventArgs e)
        {
            if (_isBusy) return;

            // Блокируем кнопку на время выполнения, чтобы избежать двойного запуска
            _isBusy = true;
            _startMenuItem.Enabled = false;
            _startMenuItem.Text = "Выполняется...";
            _trayIcon.Text = "AutoCmdRunner — Загрузка и обработка...";

            try
            {
                await RunWorkflowAsync();
                ShowNotification("Готово", "Ресурсы скачаны и обработаны скриптом.", ToolTipIcon.Info);
            }
            catch (Exception ex)
            {
                ShowNotification("Ошибка", ex.Message, ToolTipIcon.Error);
            }
            finally
            {
                // Возвращаем интерфейс в исходное состояние
                _isBusy = false;
                _startMenuItem.Enabled = true;
                _startMenuItem.Text = "Начать загрузку";
                _trayIcon.Text = "AutoCmdRunner — Готов к работе";
            }
        }

        private async Task RunWorkflowAsync()
        {
            // 0. Проверяем, существует ли локальный .cmd файл по указанному в константе пути
            if (!File.Exists(LOCAL_CMD_PATH))
                throw new FileNotFoundException($"Локальный скрипт не найден: {LOCAL_CMD_PATH}");

            // 1. Читаем буфер обмена (выполняется в UI-потоке STA, поэтому безопасно)
            if (!Clipboard.ContainsText())
                throw new Exception("В буфере обмена нет текста.");

            string pageUrl = Clipboard.GetText().Trim();
            if (!Uri.TryCreate(pageUrl, UriKind.Absolute, out Uri validUri))
                throw new Exception("В буфере обмена некорректная ссылка.");

            using (HttpClient client = new HttpClient())
            {
                client.DefaultRequestHeaders.Add("User-Agent", "Mozilla/5.0 (Windows NT 10.0; Win64; x64)");

                // 2. Скачиваем HTML
                string htmlContent = await client.GetStringAsync(validUri);

                // 3. Парсим ссылку на файл с ресурсами (при необходимости измените расширения в XPath)
                var htmlDoc = new HtmlAgilityPack.HtmlDocument();
                htmlDoc.LoadHtml(htmlContent);

                var linkNode = htmlDoc.DocumentNode.SelectSingleNode(XPATH);
                if (linkNode == null)
                    throw new Exception("Ссылка на файл ресурсов не найдена на странице.");

                string rawFileUrl = linkNode.GetAttributeValue("href", string.Empty);
                Uri fileUri = new Uri(validUri, rawFileUrl);

                // 4. Скачиваем файл ресурсов во временную папку
                string fileName = Path.GetFileName(fileUri.LocalPath);
                if (string.IsNullOrEmpty(fileName)) fileName = DEFAULT_FILENAME;
                string downloadedResourcePath = Path.Combine(Path.GetTempPath(), fileName);

                byte[] fileBytes = await client.GetByteArrayAsync(fileUri);
                File.WriteAllBytes(downloadedResourcePath, fileBytes);

                // 5. Тихо запускаем локальный .cmd и передаем ему путь к скачанному файлу ресурсов
                await Task.Run(() => ExecuteCmdSilently(LOCAL_CMD_PATH, downloadedResourcePath));
            }
        }

        private void ExecuteCmdSilently(string scriptPath, string resourcePath)
        {
            ProcessStartInfo psi = new ProcessStartInfo
            {
                FileName = "cmd.exe",
                // Двойные кавычки гарантируют корректную передачу путей с пробелами
                Arguments = $"/c \"\"{scriptPath}\" \"{resourcePath}\"\"",
                WorkingDirectory = Path.GetDirectoryName(scriptPath),
                UseShellExecute = false,
                CreateNoWindow = true,
                WindowStyle = ProcessWindowStyle.Hidden
            };

            using (Process process = Process.Start(psi))
            {
                process.WaitForExit();
            }
        }

        private void ShowNotification(string title, string message, ToolTipIcon icon)
        {
            // Всплывающее системное уведомление Windows над треем
            _trayIcon.ShowBalloonTip(3000, title, message, icon);
        }

        private void OnExitClick(object sender, EventArgs e)
        {
            // Обязательно скрываем и освобождаем иконку перед выходом, иначе она "зависнет" в трее до наведения мыши
            _trayIcon.Visible = false;
            _trayIcon.Dispose();
            Application.Exit();
        }
    }
}
