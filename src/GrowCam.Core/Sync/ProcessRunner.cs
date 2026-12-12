using System.ComponentModel;
using System.Diagnostics;
using System.Text;

namespace GrowCam.Core.Sync;

public sealed record ProcessResult(int ExitCode, byte[] Output, string Error)
{
    public string OutputText => Encoding.UTF8.GetString(Output);
}

/// <summary>Runs a program to the end. Replaced in tests to check what would be run.</summary>
public delegate ProcessResult ProcessRunner(ProcessStartInfo start, TimeSpan timeout);

public static class Processes
{
    public static ProcessResult Run(ProcessStartInfo start, TimeSpan timeout)
    {
        start.UseShellExecute = false;
        start.CreateNoWindow = true;
        start.RedirectStandardInput = true;
        start.RedirectStandardOutput = true;
        start.RedirectStandardError = true;
        start.StandardErrorEncoding = Encoding.UTF8;

        Process process;
        try
        {
            process = Process.Start(start) ?? throw new SyncException($"could not start {start.FileName}");
        }
        catch (Win32Exception error)
        {
            throw new SyncException($"could not start {start.FileName}: {error.Message}", error);
        }

        using (process)
        {
            process.StandardInput.Close();
            using var output = new MemoryStream();
            var copy = process.StandardOutput.BaseStream.CopyToAsync(output);
            var error = process.StandardError.ReadToEndAsync();
            if (!process.WaitForExit(timeout))
            {
                process.Kill(entireProcessTree: true);
                throw new SyncException($"{start.FileName} took longer than {timeout.TotalSeconds:0} seconds");
            }
            Task.WaitAll(copy, error);
            return new ProcessResult(process.ExitCode, output.ToArray(), error.Result);
        }
    }
}
