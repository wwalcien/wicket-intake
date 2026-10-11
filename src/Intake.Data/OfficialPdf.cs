using System.Diagnostics;
using Intake.Rules;

namespace Intake.Data;

public sealed record FillAttempt(byte[]? Pdf, string? Reason);

public static class OfficialPdf
{
    private static readonly Lazy<PythonLaunch?> Python = new(FindPython);

    public static FillAttempt FillImm5476(Imm5476Instruction instruction) =>
        Fill("IMM 5476", "imm5476e.pdf", instruction);

    public static FillAttempt Fill(string formName, string blankFile, Imm5476Instruction instruction)
    {
        var blank = Find("forms", "ca", blankFile);
        var script = Find("tools", "fill_imm5476.py");
        if (blank is null || script is null)
            return new FillAttempt(null, "The official " + formName + " file is not on this computer.");
        var python = Python.Value;
        if (python is null)
            return new FillAttempt(null, "Python with pikepdf is not available on this computer.");

        var directory = Directory.CreateDirectory(Path.Combine(Path.GetTempPath(), "wicket-fill-" + Guid.NewGuid().ToString("N")));
        try
        {
            var instructionPath = Path.Combine(directory.FullName, "instruction.json");
            var outputPath = Path.Combine(directory.FullName, "IMM5476.pdf");
            File.WriteAllText(instructionPath, instruction.ToJson());
            var start = new ProcessStartInfo(python.File)
            {
                UseShellExecute = false,
                CreateNoWindow = true,
                RedirectStandardOutput = true,
                RedirectStandardError = true,
                WorkingDirectory = directory.FullName
            };
            if (python.Prefix is not null)
                start.ArgumentList.Add(python.Prefix);
            start.ArgumentList.Add(script);
            start.ArgumentList.Add(blank);
            start.ArgumentList.Add(instructionPath);
            start.ArgumentList.Add(outputPath);
            using var process = Process.Start(start);
            if (process is null)
                return new FillAttempt(null, "The form filler did not start.");
            var output = process.StandardOutput.ReadToEndAsync();
            var error = process.StandardError.ReadToEndAsync();
            if (!process.WaitForExit(30_000))
            {
                try { process.Kill(entireProcessTree: true); } catch (InvalidOperationException) { }
                return new FillAttempt(null, "The form filler took too long.");
            }

            process.WaitForExit();
            _ = output.GetAwaiter().GetResult();
            _ = error.GetAwaiter().GetResult();
            if (process.ExitCode != 0 || !File.Exists(outputPath))
                return new FillAttempt(null, "The form filler did not write a PDF.");
            var bytes = File.ReadAllBytes(outputPath);
            if (bytes.Length < 1000 || bytes.Length < 5 || bytes[0] != (byte)'%' || bytes[1] != (byte)'P' || bytes[2] != (byte)'D' || bytes[3] != (byte)'F')
                return new FillAttempt(null, "The form filler did not write a PDF.");
            return new FillAttempt(bytes, null);
        }
        catch (Exception)
        {
            return new FillAttempt(null, "The form filler did not write a PDF.");
        }
        finally
        {
            try { directory.Delete(true); } catch (IOException) { }
        }
    }

    private static string? Find(params string[] parts)
    {
        var relative = Path.Combine(parts);
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        for (var i = 0; i < 8 && dir is not null; i++)
        {
            var candidate = Path.Combine(dir.FullName, relative);
            if (File.Exists(candidate))
                return candidate;
            dir = dir.Parent;
        }

        return null;
    }

    private static PythonLaunch? FindPython()
    {
        if (Imports("python", null))
            return new PythonLaunch("python", null);
        if (Imports("python3", null))
            return new PythonLaunch("python3", null);
        if (Imports("py", "-3"))
            return new PythonLaunch("py", "-3");
        return null;
    }

    private static bool Imports(string file, string? prefix)
    {
        try
        {
            var start = new ProcessStartInfo(file)
            {
                UseShellExecute = false,
                CreateNoWindow = true,
                RedirectStandardOutput = true,
                RedirectStandardError = true
            };
            if (prefix is not null)
                start.ArgumentList.Add(prefix);
            start.ArgumentList.Add("-c");
            start.ArgumentList.Add("import pikepdf");
            using var process = Process.Start(start);
            if (process is null)
                return false;
            if (!process.WaitForExit(15_000))
            {
                try { process.Kill(entireProcessTree: true); } catch (InvalidOperationException) { }
                return false;
            }

            return process.ExitCode == 0;
        }
        catch (Exception)
        {
            return false;
        }
    }

    private sealed record PythonLaunch(string File, string? Prefix);
}
