using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Globalization;
using System.Linq;
using System.Threading;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Shapes;

namespace SpeedTray;

public partial class MainWindow : Window
{
    private static readonly CultureInfo Br = CultureInfo.GetCultureInfo("pt-BR");

    private readonly SpeedTester _tester = new();
    private readonly List<SpeedResult> _history = History.Load();
    private readonly List<(double X, double Mbps)> _down = [];
    private readonly List<(double X, double Mbps)> _up = [];
    private CancellationTokenSource? _cts;
    private DateTime _hiddenAt;

    public event Action<string>? StatusChanged;

    /// <summary>Teste terminou com a janela fechada: título, texto e se deu certo.</summary>
    public event Action<string, string, bool>? FinishedInBackground;

    public MainWindow()
    {
        InitializeComponent();
        Deactivated += (_, _) => HideWindow();
        SizeChanged += (_, _) => PlaceNearTray();
        PreviewKeyDown += (_, e) => { if (e.Key == Key.Escape) HideWindow(); };
        if (_history.Count > 0) ShowResult(_history[0], $"Último teste: {FormatWhen(_history[0].When)}");
        RefreshHistory();
    }

    protected override void OnSourceInitialized(EventArgs e)
    {
        base.OnSourceInitialized(e);
        var source = (HwndSource)PresentationSource.FromVisual(this);
        source.CompositionTarget.BackgroundColor = Colors.Transparent;
        if (!Native.ApplyWindows11Look(source.Handle))
            Root.SetResourceReference(Panel.BackgroundProperty, "SolidBackgroundFillColorBaseBrush");
    }

    public void Toggle()
    {
        // Clicar no ícone tira o foco da janela e já a esconde; não reabrir nesse mesmo clique.
        if (IsVisible || DateTime.Now - _hiddenAt < TimeSpan.FromMilliseconds(300)) HideWindow();
        else ShowNearTray();
    }

    public void ShowNearTray()
    {
        bool opening = !IsVisible;
        Show();
        // Refeito a cada abertura para acompanhar trocas de tema.
        Native.ApplySystemTheme(new WindowInteropHelper(this).Handle);
        PlaceNearTray();
        if (opening && SystemParameters.ClientAreaAnimation)
            Slide.BeginAnimation(TranslateTransform.YProperty, new DoubleAnimation(40, 0, TimeSpan.FromMilliseconds(220))
            {
                EasingFunction = new CubicEase { EasingMode = EasingMode.EaseOut }
            });
        Activate();
        ActionButton.Focus();
    }

    public void HideWindow()
    {
        if (!IsVisible) return;
        _hiddenAt = DateTime.Now;
        Hide();
    }

    private void PlaceNearTray()
    {
        var area = SystemParameters.WorkArea;
        Left = area.Right - ActualWidth - 12;
        Top = area.Bottom - ActualHeight - 12;
    }

    protected override void OnClosing(CancelEventArgs e)
    {
        // Alt+F4 só esconde; quem encerra é o "Sair" do menu da bandeja.
        if (!Dispatcher.HasShutdownStarted)
        {
            e.Cancel = true;
            HideWindow();
        }
        base.OnClosing(e);
    }

    private void ActionButton_Click(object sender, RoutedEventArgs e)
    {
        if (_cts is null) StartTest();
        else _cts.Cancel();
    }

    public async void StartTest()
    {
        if (_cts is not null) return;
        using var cts = _cts = new CancellationTokenSource();

        _down.Clear();
        _up.Clear();
        DrawChart();
        DownText.Text = UpText.Text = PingText.Text = "–";
        JitterText.Text = "ms";
        ActionButton.Content = "Cancelar";
        ActionButton.SetResourceReference(StyleProperty, typeof(Button));

        try
        {
            // Relatórios atrasados de um teste já encerrado são ignorados.
            var progress = new Progress<Progress>(p => { if (_cts == cts) OnProgress(p); });
            var result = await _tester.RunAsync(progress, cts.Token);
            _cts = null;
            _history.Insert(0, result);
            History.Save(_history);
            RefreshHistory();
            ShowResult(result, "Teste concluído");
            string summary = $"↓ {Speed(result.DownMbps)}  ↑ {Speed(result.UpMbps)} Mbps  ping {result.PingMs.ToString("0", Br)} ms";
            StatusChanged?.Invoke("SpeedTray – " + summary);
            if (!IsVisible) FinishedInBackground?.Invoke("Teste de velocidade concluído", summary, true);
        }
        catch (OperationCanceledException)
        {
            ShowStopped("Teste cancelado");
        }
        catch (Exception ex)
        {
            string message = ex is SpeedTestException ? ex.Message : "Erro inesperado: " + ex.Message;
            ShowStopped(message);
            if (!IsVisible) FinishedInBackground?.Invoke("O teste não terminou", message, false);
        }
        finally
        {
            _cts = null;
            Bar.Value = 0;
            ActionButton.Content = "Testar de novo";
            ActionButton.SetResourceReference(StyleProperty, "AccentButtonStyle");
        }
    }

    private void OnProgress(Progress p)
    {
        string value = p.Phase == Phase.Ping ? p.Value.ToString("0", Br) : Speed(p.Value);
        if (p.IsAverage)
        {
            (p.Phase == Phase.Download ? DownText : UpText).Text = value;
            return;
        }
        PhaseText.Text = p.Phase switch
        {
            Phase.Ping => "Medindo ping…",
            Phase.Download => "Medindo download…",
            _ => "Medindo upload…"
        };
        BigValue.Text = p.Fraction == 0 ? "–" : value;
        BigUnit.Text = p.Phase == Phase.Ping ? "ms" : "Mbps";
        Bar.SetResourceReference(ForegroundProperty,
            p.Phase == Phase.Upload ? "SystemFillColorCautionBrush" : "AccentTextFillColorPrimaryBrush");
        Bar.Value = p.Fraction;
        if (p.Fraction == 0) return;

        switch (p.Phase)
        {
            case Phase.Ping: PingText.Text = value; break;
            case Phase.Download: DownText.Text = value; _down.Add((p.Fraction, p.Value)); break;
            case Phase.Upload: UpText.Text = value; _up.Add((p.Fraction, p.Value)); break;
        }
        DrawChart();
        StatusChanged?.Invoke($"SpeedTray – {PhaseText.Text} {value} {BigUnit.Text}");
    }

    private void ShowResult(SpeedResult r, string title)
    {
        PhaseText.Text = title;
        BigValue.Text = Speed(r.DownMbps);
        BigUnit.Text = "Mbps de download";
        DownText.Text = Speed(r.DownMbps);
        UpText.Text = Speed(r.UpMbps);
        PingText.Text = r.PingMs.ToString("0", Br);
        JitterText.Text = $"ms (± {r.JitterMs.ToString("0.#", Br)})";
    }

    private void ShowStopped(string message)
    {
        PhaseText.Text = message;
        BigValue.Text = DownText.Text = UpText.Text = PingText.Text = "–";
        BigUnit.Text = "Mbps";
        _down.Clear();
        _up.Clear();
        DrawChart();
        StatusChanged?.Invoke("SpeedTray – " + message);
    }

    private void DrawChart()
    {
        // Mesma escala para as duas linhas, para dar para comparar download e upload.
        double max = Math.Max(1, _down.Concat(_up).Select(p => p.Mbps).DefaultIfEmpty().Max());
        Plot(DownLine, DownArea, _down);
        Plot(UpLine, UpArea, _up);

        void Plot(Polyline line, Polygon area, List<(double X, double Mbps)> data)
        {
            var points = data.Select(p =>
                new Point(p.X * Chart.ActualWidth, Chart.Height - 2 - p.Mbps / max * (Chart.Height - 4))).ToList();
            line.Points = new PointCollection(points);
            area.Points = points.Count == 0 ? [] : new PointCollection(
                [new Point(points[0].X, Chart.Height), .. points, new Point(points[^1].X, Chart.Height)]);
        }
    }

    private void RefreshHistory()
    {
        HistoryPanel.Visibility = _history.Count > 0 ? Visibility.Visible : Visibility.Collapsed;
        HistoryList.ItemsSource = _history.Take(5).Select(r => new
        {
            When = FormatWhen(r.When),
            Down = Speed(r.DownMbps),
            Up = Speed(r.UpMbps),
            Ping = r.PingMs.ToString("0", Br) + " ms"
        }).ToList();
    }

    private static string FormatWhen(DateTime when) =>
        when.Date == DateTime.Today ? "hoje " + when.ToString("HH:mm", Br) : when.ToString("dd/MM HH:mm", Br);

    private static string Speed(double mbps) => mbps.ToString(mbps < 100 ? "0.0" : "0", Br);
}
