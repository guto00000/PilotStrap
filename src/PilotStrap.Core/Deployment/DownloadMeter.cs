using System.Globalization;

namespace PilotStrap.Core.Deployment;

/// <summary>
/// Progresso do download do Roblox em bytes: quanto já veio, velocidade (média dos últimos segundos) e tempo restante.
/// Seguro para vários downloads em paralelo. O relógio é injetável para teste.
/// </summary>
public sealed class DownloadMeter
{
    public static readonly TimeSpan SpeedWindow = TimeSpan.FromSeconds(3);
    public static readonly TimeSpan ReportInterval = TimeSpan.FromMilliseconds(250);

    private static readonly CultureInfo PtBr = CultureInfo.GetCultureInfo("pt-BR");

    private readonly Func<DateTimeOffset> _clock;
    private readonly object _lock = new();
    private readonly Queue<(DateTimeOffset At, long Bytes)> _samples = new();
    private long _bytes;
    private DateTimeOffset _lastReport = DateTimeOffset.MinValue;

    public DownloadMeter(long totalBytes, Func<DateTimeOffset>? clock = null)
    {
        TotalBytes = Math.Max(0, totalBytes);
        _clock = clock ?? (() => DateTimeOffset.UtcNow);
    }

    public long TotalBytes { get; }

    public long DownloadedBytes
    {
        get { lock (_lock) { return Math.Clamp(_bytes, 0, TotalBytes); } }
    }

    /// <summary>0 a 1.</summary>
    public double Fraction => TotalBytes == 0 ? 0 : (double)DownloadedBytes / TotalBytes;

    /// <summary>Soma bytes (negativo = desfaz uma tentativa que falhou no meio).</summary>
    public void Add(long bytes)
    {
        lock (_lock)
        {
            _bytes += bytes;
            var now = _clock();
            _samples.Enqueue((now, _bytes));
            while (_samples.Count > 2 && now - _samples.Peek().At > SpeedWindow)
            {
                _samples.Dequeue();
            }
        }
    }

    /// <summary>Bytes por segundo na janela recente (0 enquanto não há amostras suficientes).</summary>
    public double BytesPerSecond
    {
        get
        {
            lock (_lock)
            {
                if (_samples.Count < 2)
                {
                    return 0;
                }

                var first = _samples.Peek();
                var seconds = (_clock() - first.At).TotalSeconds;
                return seconds <= 0.2 ? 0 : Math.Max(0, (_bytes - first.Bytes) / seconds);
            }
        }
    }

    /// <summary>True no máximo a cada <see cref="ReportInterval"/> (para não inundar a interface).</summary>
    public bool ShouldReport()
    {
        lock (_lock)
        {
            var now = _clock();
            if (now - _lastReport < ReportInterval)
            {
                return false;
            }

            _lastReport = now;
            return true;
        }
    }

    /// <summary>Ex.: "Baixando 45,2 de 120 MB · 8,4 MB/s · ~9 s".</summary>
    public string Describe()
    {
        var text = $"Baixando {Mb(DownloadedBytes)} de {Mb(TotalBytes)} MB";
        var speed = BytesPerSecond;
        if (speed > 0)
        {
            text += $" · {Mb((long)speed)} MB/s";
            var remaining = TotalBytes - DownloadedBytes;
            if (remaining > 0)
            {
                text += $" · ~{FormatEta(TimeSpan.FromSeconds(remaining / speed))}";
            }
        }

        return text;
    }

    public static string FormatEta(TimeSpan eta) => eta.TotalSeconds switch
    {
        < 1 => "1 s",
        < 60 => $"{Math.Ceiling(eta.TotalSeconds):0} s",
        < 3600 => $"{(int)eta.TotalMinutes} min {eta.Seconds:00} s",
        _ => "mais de 1 h"
    };

    private static string Mb(long bytes)
    {
        var mb = bytes / 1048576.0;
        return mb >= 100 ? mb.ToString("0", PtBr) : mb.ToString("0.0", PtBr);
    }
}
