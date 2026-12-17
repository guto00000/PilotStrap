namespace PilotStrap.Core.UI;

/// <summary>Etapas do launch com o tempo de cada uma. Se travar ou falhar, dá para ver em qual parou.</summary>
public sealed class LaunchSteps
{
    private readonly List<(string Name, TimeSpan Time)> _done = [];
    private string? _current;
    private TimeSpan _startedAt;

    /// <summary>Etapa a que um texto de progresso pertence; null = continua na etapa atual.</summary>
    public static string? StepOf(string status) => status switch
    {
        _ when status.StartsWith("Procurando servidor", StringComparison.Ordinal) => "Servidor",
        _ when status.StartsWith("Verificando", StringComparison.Ordinal) => "Versão",
        _ when status.StartsWith("Consultando", StringComparison.Ordinal) || status.StartsWith("Baixando", StringComparison.Ordinal) => "Download",
        _ when status.StartsWith("Preparando", StringComparison.Ordinal) => "Opções",
        _ when status.StartsWith("Abrindo", StringComparison.Ordinal) => "Abrir",
        _ => null
    };

    public void Report(string status, TimeSpan now)
    {
        if (StepOf(status) is not { } step || step == _current)
        {
            return;
        }

        if (_current is not null)
        {
            _done.Add((_current, now - _startedAt));
        }

        (_current, _startedAt) = (step, now);
    }

    /// <summary>"✓ Versão 0,4 s   ✓ Download 12 s   • Abrir 1 s" (ou ✗ na etapa que falhou).</summary>
    public string Describe(TimeSpan now, bool failed = false) => string.Join("   ", _done
        .Select(s => $"✓ {s.Name} {Seconds(s.Time)}")
        .Concat(_current is null ? [] : [$"{(failed ? "✗" : "•")} {_current} {Seconds(now - _startedAt)}"]));

    private static string Seconds(TimeSpan t) => t.TotalSeconds < 10 ? $"{t.TotalSeconds:0.0} s" : $"{t.TotalSeconds:0} s";
}
