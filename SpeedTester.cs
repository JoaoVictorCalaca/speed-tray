using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Net;
using System.Net.Http;
using System.Threading;
using System.Threading.Tasks;

namespace SpeedTray;

public enum Phase { Ping, Download, Upload }

/// <param name="Value">ms no ping, Mbps em download/upload.</param>
/// <param name="Fraction">Andamento da fase, de 0 a 1.</param>
/// <param name="IsAverage">Valor final da fase, e não a leitura do momento.</param>
public record Progress(Phase Phase, double Value, double Fraction, bool IsAverage = false);

public record SpeedResult(DateTime When, double PingMs, double JitterMs, double DownMbps, double UpMbps);

public class SpeedTestException(string message, Exception? inner = null) : Exception(message, inner);

/// <summary>Mede a conexão usando os endpoints públicos do speed.cloudflare.com.</summary>
public sealed class SpeedTester
{
    private const string BaseUrl = "https://speed.cloudflare.com/";
    private const int PingSamples = 12;
    private const int DownStreams = 6;
    private const int UpStreams = 4;
    private const int RequestBytes = 25_000_000;
    private static readonly TimeSpan PhaseTime = TimeSpan.FromSeconds(9);

    /// <summary>Trecho inicial descartado: o TCP ainda está acelerando.</summary>
    private static readonly TimeSpan Warmup = TimeSpan.FromSeconds(2);

    // HTTP/1.1 de propósito: cada requisição paralela usa sua própria conexão TCP.
    private static readonly HttpClient Http = new(new SocketsHttpHandler
    {
        ConnectTimeout = TimeSpan.FromSeconds(8),
        PooledConnectionLifetime = TimeSpan.FromMinutes(2)
    })
    {
        BaseAddress = new Uri(BaseUrl),
        Timeout = Timeout.InfiniteTimeSpan,
        DefaultRequestVersion = HttpVersion.Version11
    };

    public async Task<SpeedResult> RunAsync(IProgress<Progress> progress, CancellationToken ct)
    {
        var (ping, jitter) = await MeasurePingAsync(progress, ct);
        double down = await MeasureThroughputAsync(Phase.Download, DownStreams, DownloadOnceAsync, progress, ct);
        double up = await MeasureThroughputAsync(Phase.Upload, UpStreams, UploadOnceAsync, progress, ct);
        return new SpeedResult(DateTime.Now, ping, jitter, down, up);
    }

    private static async Task<(double Ping, double Jitter)> MeasurePingAsync(IProgress<Progress> progress, CancellationToken ct)
    {
        progress.Report(new(Phase.Ping, 0, 0));
        var samples = new List<double>();
        try
        {
            // A amostra 0 só abre a conexão (DNS + TCP + TLS) e é descartada.
            for (int i = 0; i <= PingSamples; i++)
            {
                using var timeout = CancellationTokenSource.CreateLinkedTokenSource(ct);
                timeout.CancelAfter(TimeSpan.FromSeconds(10));
                var sw = Stopwatch.StartNew();
                using var response = await Http.GetAsync("__down?bytes=0", timeout.Token);
                double ms = sw.Elapsed.TotalMilliseconds;
                ThrowIfLimited(response);
                response.EnsureSuccessStatusCode();
                if (i == 0) continue;
                samples.Add(Math.Max(0.1, ms - ServerTime(response)));
                progress.Report(new(Phase.Ping, Median(samples), (double)i / PingSamples));
            }
        }
        catch (Exception ex) when (!ct.IsCancellationRequested && ex is HttpRequestException or OperationCanceledException)
        {
            ct.ThrowIfCancellationRequested();
            throw new SpeedTestException("Sem conexão com o servidor de teste. Verifique sua internet.", ex);
        }
        double jitter = samples.Zip(samples.Skip(1), (a, b) => Math.Abs(a - b)).Average();
        return (Median(samples), jitter);
    }

    private static async Task<double> MeasureThroughputAsync(
        Phase phase, int streams, Func<Action<int>, CancellationToken, Task> transfer,
        IProgress<Progress> progress, CancellationToken ct)
    {
        long total = 0;
        bool limited = false;
        Exception? lastError = null;
        using var stop = CancellationTokenSource.CreateLinkedTokenSource(ct);

        async Task Worker()
        {
            while (!stop.IsCancellationRequested)
            {
                try
                {
                    await transfer(n => Interlocked.Add(ref total, n), stop.Token);
                }
                catch (OperationCanceledException) when (stop.IsCancellationRequested) { }
                catch (SpeedTestException ex)
                {
                    lastError = ex;
                    Volatile.Write(ref limited, true);
                    return;
                }
                catch (Exception ex) when (ex is HttpRequestException or IOException or OperationCanceledException)
                {
                    if (stop.IsCancellationRequested) return;
                    lastError = ex;
                    try { await Task.Delay(300, stop.Token); } catch (OperationCanceledException) { }
                }
            }
        }

        progress.Report(new(phase, 0, 0));
        var clock = Stopwatch.StartNew();
        var workers = Enumerable.Range(0, streams).Select(_ => Task.Run(Worker)).ToArray();
        var points = new List<(double T, long Bytes)> { (0, 0) };
        try
        {
            while (clock.Elapsed < PhaseTime && !Volatile.Read(ref limited))
            {
                await Task.Delay(150, ct);
                var now = (T: clock.Elapsed.TotalSeconds, Bytes: Interlocked.Read(ref total));
                points.Add(now);
                // Valor ao vivo: média do último segundo.
                var from = points.Last(p => p.T <= Math.Max(0, now.T - 1));
                progress.Report(new(phase, Mbps(from, now), Math.Min(1, now.T / PhaseTime.TotalSeconds)));
            }
        }
        finally
        {
            stop.Cancel();
            await Task.WhenAll(workers);
        }

        var start = points.FirstOrDefault(p => p.T >= Warmup.TotalSeconds, points[^1]);
        var end = points[^1];
        // Se o servidor limitou cedo demais, não há janela confiável para calcular a média.
        if (end.T - start.T < 2 || end.Bytes == start.Bytes)
            throw lastError as SpeedTestException
                ?? new SpeedTestException("A conexão caiu durante o teste. Tente de novo.", lastError);
        double average = Mbps(start, end);
        progress.Report(new(phase, average, 1, IsAverage: true));
        return average;
    }

    private static async Task DownloadOnceAsync(Action<int> count, CancellationToken ct)
    {
        using var response = await Http.GetAsync($"__down?bytes={RequestBytes}", HttpCompletionOption.ResponseHeadersRead, ct);
        ThrowIfLimited(response);
        response.EnsureSuccessStatusCode();
        await using var stream = await response.Content.ReadAsStreamAsync(ct);
        var buffer = new byte[81920];
        int read;
        while ((read = await stream.ReadAsync(buffer, ct)) > 0) count(read);
    }

    private static async Task UploadOnceAsync(Action<int> count, CancellationToken ct)
    {
        using var content = new CountingContent(RequestBytes, count);
        using var response = await Http.PostAsync("__up", content, ct);
        ThrowIfLimited(response);
        response.EnsureSuccessStatusCode();
    }

    private static void ThrowIfLimited(HttpResponseMessage response)
    {
        if (response.StatusCode is HttpStatusCode.TooManyRequests or HttpStatusCode.Forbidden)
            throw new SpeedTestException("O servidor limitou os testes por excesso de uso. Tente em alguns minutos.");
    }

    /// <summary>Tempo gasto dentro do servidor, que não faz parte da latência da rede.</summary>
    private static double ServerTime(HttpResponseMessage response)
    {
        if (!response.Headers.TryGetValues("Server-Timing", out var values)) return 0;
        foreach (var part in string.Join(",", values).Split(',', ';'))
        {
            var text = part.Trim();
            if (text.StartsWith("dur=") &&
                double.TryParse(text[4..], NumberStyles.Float, CultureInfo.InvariantCulture, out double ms))
                return ms;
        }
        return 0;
    }

    private static double Mbps((double T, long Bytes) a, (double T, long Bytes) b) =>
        b.T <= a.T ? 0 : (b.Bytes - a.Bytes) * 8 / (b.T - a.T) / 1_000_000;

    private static double Median(List<double> values)
    {
        var s = values.Order().ToArray();
        return s.Length % 2 == 1 ? s[s.Length / 2] : (s[s.Length / 2 - 1] + s[s.Length / 2]) / 2;
    }

    /// <summary>Corpo de upload com dados aleatórios que conta os bytes conforme são enviados.</summary>
    private sealed class CountingContent(long size, Action<int> count) : HttpContent
    {
        private static readonly byte[] Chunk = MakeChunk();

        private static byte[] MakeChunk()
        {
            var data = new byte[65536];
            Random.Shared.NextBytes(data);
            return data;
        }

        protected override Task SerializeToStreamAsync(Stream stream, TransportContext? context) =>
            SerializeToStreamAsync(stream, context, CancellationToken.None);

        protected override async Task SerializeToStreamAsync(Stream stream, TransportContext? context, CancellationToken ct)
        {
            for (long left = size; left > 0;)
            {
                int n = (int)Math.Min(left, Chunk.Length);
                await stream.WriteAsync(Chunk.AsMemory(0, n), ct);
                count(n);
                left -= n;
            }
        }

        protected override bool TryComputeLength(out long length)
        {
            length = size;
            return true;
        }
    }
}
