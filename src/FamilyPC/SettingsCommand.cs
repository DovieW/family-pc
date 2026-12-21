using System.Globalization;
using System.Security.Cryptography;
using System.Text.Json;

namespace FamilyPC;

public static class SettingsCommand
{
    public static int Run(string[] args, TextWriter output, TextWriter error)
    {
        var action = args.FirstOrDefault();
        bool apply = action == "apply-settings";
        int expected = 0;
        if (action is not ("export-settings" or "check-settings" or "apply-settings") ||
            (apply ? args.Length is not (4 or 5) : args.Length != 3) ||
            (apply && (!int.TryParse(args[3], NumberStyles.None, CultureInfo.InvariantCulture, out expected) || expected < 1)))
        {
            error.WriteLine("Supply the store, settings file and (to apply) the positive policy revision from check-settings.");
            return 2;
        }

        try
        {
            var store = new Files(Path.GetFullPath(args[1]));
            var computer = store.LoadDevice();
            var policy = store.LoadPolicy(computer);
            var revision = policy.Revision;
            IReadOnlyList<SettingChange>? comparison = null;
            string? review = null;
            string file = Path.GetFullPath(args[2]);
            if (action == "export-settings")
            {
                Files.Write(file, FamilySettings.From(policy), overwrite:false);
            }
            else
            {
                var settings = FamilySettings.Read(file);
                // Hash the exact validated object to bind the CLI review to what
                // will be imported. Never reread the file between review and use.
                review = Convert.ToHexString(SHA256.HashData(JsonSerializer.SerializeToUtf8Bytes(settings,Files.Json)));
                if (apply)
                {
                    if (args.Length == 5 && args[4] != review)
                    {
                        error.WriteLine("The reviewed settings file changed. Run check-settings again.");
                        return 3;
                    }
                    new Control(computer, store, TimeProvider.System, false).Import(settings, expected);
                    revision = checked(expected + 1);
                }
                else comparison = SettingsDiff.Between(policy,settings.Merge(policy,computer));
            }
            output.WriteLine(JsonSerializer.Serialize(new { action, revision, profiles = computer.Children.Length, changes = comparison?.Count, review, comparison }, new JsonSerializerOptions(JsonSerializerDefaults.Web)));
            return 0;
        }
        catch (StalePolicyException)
        {
            error.WriteLine("The policy changed. Review a fresh export before applying your settings.");
            return 3;
        }
        catch (JsonException e)
        {
            error.WriteLine($"Invalid or incomplete settings at {e.Path} (line {e.LineNumber + 1}). Compare with a fresh export.");
        }
        catch (Exception e) when (e is InvalidDataException or FormatException or ArgumentException or OverflowException)
        {
            error.WriteLine(e is InvalidDataException ? e.Message : "Check the enrollment, dates and values in your settings.");
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            error.WriteLine("Check file permissions, the store and the settings path. Exports require a new file.");
        }
        return 1;
    }
}
