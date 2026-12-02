using System.Windows;
using System.Windows.Shell;

namespace PilotStrap.Core.UI;

/// <summary>
/// Progresso do preparo/download do Roblox no ícone da barra de tarefas (como Bloxstrap/Fishstrap): dá para minimizar e
/// acompanhar. Some sozinho ao chegar em 100%; erro deixa o ícone vermelho até a próxima tentativa.
/// </summary>
public static class TaskbarProgress
{
    public static void Report(Window window, double progress)
    {
        var info = window.TaskbarItemInfo ??= new TaskbarItemInfo();
        var (state, value) = Map(progress);
        info.ProgressState = state;
        info.ProgressValue = value;
    }

    public static void Error(Window window)
    {
        var info = window.TaskbarItemInfo ??= new TaskbarItemInfo();
        info.ProgressState = TaskbarItemProgressState.Error;
        info.ProgressValue = 1;
    }

    public static void Clear(Window window)
    {
        if (window.TaskbarItemInfo is { } info)
        {
            info.ProgressState = TaskbarItemProgressState.None;
        }
    }

    /// <summary>Estado e valor para um progresso 0..1 (puro, para teste). ≥ 1 limpa; valores fora da faixa são cortados.</summary>
    public static (TaskbarItemProgressState State, double Value) Map(double progress)
    {
        if (double.IsNaN(progress) || progress >= 1)
        {
            return (TaskbarItemProgressState.None, 0);
        }

        return (TaskbarItemProgressState.Normal, Math.Clamp(progress, 0, 1));
    }
}
