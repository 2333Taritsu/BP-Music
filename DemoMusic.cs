using System.IO;
using System.Text;

namespace BPMusic;

internal static class DemoMusic
{
    public static IReadOnlyDictionary<GameStage, string> Prepare()
    {
        var folder = Path.Combine(PlayerSettings.DataDirectory, "demo-v1");
        Directory.CreateDirectory(folder);
        var themes = new (GameStage Stage, string Name, int Key, int Bpm)[]
        {
            (GameStage.Lobby, "大厅 · 暖场", 57, 92),
            (GameStage.Ban, "禁用 · 交锋", 48, 132),
            (GameStage.Pick, "选人 · 集结", 55, 122),
            (GameStage.Results, "结算 · 返场", 60, 98)
        };

        var paths = new Dictionary<GameStage, string>();
        foreach (var theme in themes)
        {
            var path = Path.Combine(folder, theme.Name + ".wav");
            if (!File.Exists(path))
                WriteTheme(path, theme.Key, theme.Bpm);
            paths.Add(theme.Stage, path);
        }
        return paths;
    }

    private static void WriteTheme(string path, int key, int beatsPerMinute)
    {
        const int rate = 24_000;
        int[] chordRoots = { 0, 5, -5, -2 };
        int[] arpeggio = { 0, 7, 12, 15, 12, 7, 19, 15 };
        double beatLength = 60.0 / beatsPerMinute;
        int samples = (int)(16 * beatLength * rate);
        string temporary = path + $".{Guid.NewGuid():N}.tmp";

        try
        {
            using (var output = new BinaryWriter(File.Create(temporary), Encoding.ASCII))
            {
                output.Write("RIFF"u8);
                output.Write(36 + samples * 2);
                output.Write("WAVEfmt "u8);
                output.Write(16);
                output.Write((short)1);
                output.Write((short)1);
                output.Write(rate);
                output.Write(rate * 2);
                output.Write((short)2);
                output.Write((short)16);
                output.Write("data"u8);
                output.Write(samples * 2);
                for (int i = 0; i < samples; i++)
                {
                    double time = (double)i / rate;
                    double beat = time / beatLength;
                    int root = key + chordRoots[(int)beat / 4];
                    int step = (int)(beat * 2);
                    double stepTime = time - step * beatLength / 2;
                    double beatTime = time - (int)beat * beatLength;
                    double melody = Tone(root + arpeggio[step % arpeggio.Length], stepTime)
                        * Math.Min(1, stepTime * 180) * Math.Exp(-13 * stepTime);
                    double bass = Tone(root - 12, beatTime)
                        * Math.Min(1, beatTime * 100) * Math.Exp(-5 * beatTime);
                    double kick = Math.Sin(Math.Tau * (47 * beatTime + 2 * (1 - Math.Exp(-30 * beatTime))))
                        * Math.Exp(-29 * beatTime);
                    double fade = Math.Min(1, Math.Min(time * 18, (samples - i) * 6.0 / rate));
                    output.Write((short)((0.22 * melody + 0.22 * bass + 0.17 * kick) * fade * short.MaxValue));
                }
            }
            File.Move(temporary, path, overwrite: true);
        }
        finally
        {
            if (File.Exists(temporary))
                File.Delete(temporary);
        }
    }

    private static double Tone(int midiNote, double time)
    {
        double phase = Math.Tau * 440 * Math.Pow(2, (midiNote - 69) / 12.0) * time;
        return 0.82 * Math.Sin(phase) + 0.18 * Math.Sin(2 * phase);
    }
}
