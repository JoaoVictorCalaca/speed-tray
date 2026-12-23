using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.Json;

namespace SpeedTray;

/// <summary>Últimos resultados, do mais novo para o mais antigo, em %LOCALAPPDATA%\SpeedTray.</summary>
public static class History
{
    private const int Max = 100;
    private static readonly string FilePath = Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "SpeedTray", "historico.json");

    public static List<SpeedResult> Load()
    {
        try
        {
            return JsonSerializer.Deserialize<List<SpeedResult>>(File.ReadAllText(FilePath)) ?? [];
        }
        catch (Exception ex) when (ex is IOException or JsonException or UnauthorizedAccessException)
        {
            return [];
        }
    }

    public static void Save(IEnumerable<SpeedResult> items)
    {
        try
        {
            Directory.CreateDirectory(Path.GetDirectoryName(FilePath)!);
            File.WriteAllText(FilePath, JsonSerializer.Serialize(items.Take(Max)));
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            // Perder o histórico não deve impedir de mostrar o resultado.
        }
    }
}
