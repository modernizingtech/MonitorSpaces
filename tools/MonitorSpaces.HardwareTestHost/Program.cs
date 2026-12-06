using System.Globalization;
using System.Windows.Forms;

namespace MonitorSpaces.HardwareTestHost;

internal static class Program
{
    [STAThread]
    private static void Main(string[] args)
    {
        ApplicationConfiguration.Initialize();
        var options = Options.Parse(args);
        var forms = new List<Form>(options.Count);
        for (var index = 0; index < options.Count; index++)
        {
            var title = options.Count == 1 ? options.Title : $"{options.Title} {index + 1}";
            var form = new Form
            {
                Text = title,
                StartPosition = FormStartPosition.Manual,
                Bounds = new Rectangle(options.X + (index * 48), options.Y + (index * 48), options.Width, options.Height),
                MinimizeBox = true,
                MaximizeBox = true,
                ShowInTaskbar = !options.Owned || index == 0,
            };
            form.Controls.Add(new Label
            {
                Text = title,
                Dock = DockStyle.Fill,
                TextAlign = ContentAlignment.MiddleCenter,
            });
            forms.Add(form);
        }

        using var context = new TestApplicationContext(forms);
        forms[0].Show();
        for (var index = 1; index < forms.Count; index++)
        {
            if (options.Owned)
            {
                forms[index].Show(forms[0]);
            }
            else
            {
                forms[index].Show();
            }
        }

        Application.Run(context);
    }

    private sealed class TestApplicationContext : ApplicationContext
    {
        private int _openFormCount;

        public TestApplicationContext(IReadOnlyList<Form> forms)
        {
            _openFormCount = forms.Count;
            foreach (var form in forms)
            {
                form.FormClosed += OnFormClosed;
            }
        }

        private void OnFormClosed(object? sender, FormClosedEventArgs e)
        {
            if (Interlocked.Decrement(ref _openFormCount) == 0)
            {
                ExitThread();
            }
        }
    }

    private sealed record Options(string Title, int X, int Y, int Width, int Height, int Count, bool Owned)
    {
        public static Options Parse(string[] args)
        {
            var values = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
            var flags = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            for (var index = 0; index < args.Length; index++)
            {
                if (!args[index].StartsWith("--", StringComparison.Ordinal))
                {
                    continue;
                }

                if (index + 1 < args.Length && !args[index + 1].StartsWith("--", StringComparison.Ordinal))
                {
                    values[args[index]] = args[++index];
                }
                else
                {
                    flags.Add(args[index]);
                }
            }

            return new Options(
                GetString(values, "--title", "MonitorSpaces Hardware Test"),
                GetInt(values, "--x", 100),
                GetInt(values, "--y", 100),
                Math.Max(320, GetInt(values, "--width", 720)),
                Math.Max(240, GetInt(values, "--height", 520)),
                Math.Clamp(GetInt(values, "--count", 1), 1, 8),
                flags.Contains("--owned"));
        }

        private static string GetString(IReadOnlyDictionary<string, string> values, string key, string fallback) =>
            values.TryGetValue(key, out var value) && !string.IsNullOrWhiteSpace(value) ? value : fallback;

        private static int GetInt(IReadOnlyDictionary<string, string> values, string key, int fallback) =>
            values.TryGetValue(key, out var value) &&
            int.TryParse(value, NumberStyles.Integer, CultureInfo.InvariantCulture, out var parsed)
                ? parsed
                : fallback;
    }
}
