using System;
using System.Threading;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Interop;
using Microsoft.Win32;
using Forms = System.Windows.Forms;

namespace SpeedTray;

public partial class App : Application
{
    private const string RunKey = @"Software\Microsoft\Windows\CurrentVersion\Run";
    private const string AppName = "SpeedTray";

    /// <summary>Usado na inicialização com o Windows: sobe sem abrir a janela.</summary>
    private const string HiddenArg = "--bandeja";

    private Mutex? _mutex;
    private EventWaitHandle? _showSignal;
    private Forms.NotifyIcon? _tray;
    private MainWindow _window = null!;
    private ContextMenu _menu = null!;

    protected override void OnStartup(StartupEventArgs e)
    {
        base.OnStartup(e);

        // Instância única: abrir o app de novo só mostra a janela da que já está rodando.
        _showSignal = new EventWaitHandle(false, EventResetMode.AutoReset, @"Local\SpeedTray.Show");
        _mutex = new Mutex(true, @"Local\SpeedTray.Instance", out bool first);
        if (!first)
        {
            _showSignal.Set();
            Shutdown();
            return;
        }
        ThreadPool.RegisterWaitForSingleObject(_showSignal,
            (_, _) => Dispatcher.BeginInvoke(() => _window.ShowNearTray()), null, Timeout.Infinite, false);

        _window = new MainWindow();
        CreateTray();
        _window.StatusChanged += text => _tray!.Text = text.Length > 127 ? text[..127] : text;
        _window.FinishedInBackground += (title, text, ok) =>
            _tray!.ShowBalloonTip(6000, title, text, ok ? Forms.ToolTipIcon.Info : Forms.ToolTipIcon.Warning);

        if (Array.IndexOf(e.Args, HiddenArg) < 0)
            _window.ShowNearTray();
    }

    private void CreateTray()
    {
        using var stream = GetResourceStream(new Uri("pack://application:,,,/icon.ico")).Stream;
        _menu = CreateMenu();

        _tray = new Forms.NotifyIcon
        {
            Icon = new System.Drawing.Icon(stream, Forms.SystemInformation.SmallIconSize),
            Text = "SpeedTray – clique para testar a internet",
            Visible = true
        };
        _tray.MouseClick += (_, e) =>
        {
            if (e.Button == Forms.MouseButtons.Left) _window.Toggle();
            else if (e.Button == Forms.MouseButtons.Right) OpenMenu();
        };
        _tray.BalloonTipClicked += (_, _) => _window.ShowNearTray();
    }

    // Menu WPF em vez do ContextMenuStrip, para herdar o visual do Windows 11.
    private ContextMenu CreateMenu()
    {
        var autoStart = new MenuItem { Header = "Iniciar com o Windows", IsCheckable = true };
        autoStart.Click += (_, _) => SetAutoStart(autoStart.IsChecked);

        var menu = new ContextMenu { Placement = PlacementMode.MousePoint };
        menu.Items.Add(Item("Testar agora", () => { _window.ShowNearTray(); _window.StartTest(); }));
        menu.Items.Add(Item("Abrir", () => _window.ShowNearTray()));
        menu.Items.Add(new Separator());
        menu.Items.Add(autoStart);
        menu.Items.Add(new Separator());
        menu.Items.Add(Item("Sair", Shutdown));
        menu.Opened += (_, _) => autoStart.IsChecked = IsAutoStart();
        return menu;

        static MenuItem Item(string text, Action action)
        {
            var item = new MenuItem { Header = text };
            item.Click += (_, _) => action();
            return item;
        }
    }

    private void OpenMenu()
    {
        // Esconder antes: se a janela perder o foco com o menu aberto, ele fecha junto.
        _window.HideWindow();
        _menu.IsOpen = true;
        // Sem o foco, o menu não fecharia ao clicar fora dele.
        if (PresentationSource.FromVisual(_menu) is HwndSource source)
            Native.SetForegroundWindow(source.Handle);
    }

    private static string AutoStartCommand => $"\"{Environment.ProcessPath}\" {HiddenArg}";

    private static bool IsAutoStart()
    {
        using var key = Registry.CurrentUser.OpenSubKey(RunKey);
        return key?.GetValue(AppName) as string == AutoStartCommand;
    }

    private static void SetAutoStart(bool on)
    {
        using var key = Registry.CurrentUser.CreateSubKey(RunKey);
        if (on) key.SetValue(AppName, AutoStartCommand);
        else key.DeleteValue(AppName, false);
    }

    protected override void OnExit(ExitEventArgs e)
    {
        // Sem o Dispose o ícone fica "fantasma" na bandeja até passar o mouse.
        _tray?.Dispose();
        _mutex?.Dispose();
        base.OnExit(e);
    }
}
