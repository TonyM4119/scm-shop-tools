// Updater.exe - tiny helper that swaps the Glass Door app files after it closes.
// The app can't overwrite its own running .exe/.dll, so it stages the new files in
// a _pending folder, launches this, and exits. This waits for the app to close,
// copies the staged files over the live ones, then reopens the app.
//
//   Updater.exe <pid> <pendingDir> <targetDir> <exeToLaunch>
//
// Build:
//   mcs -target:winexe -platform:x86 -sdk:4.5 -out:Updater.exe Updater.cs

using System;
using System.Diagnostics;
using System.IO;
using System.Threading;

class Updater
{
    static int Main(string[] a)
    {
        if (a.Length < 4) return 1;
        int pid; int.TryParse(a[0], out pid);
        string pending = a[1], target = a[2], exe = a[3];

        // Wait for the Glass Door app to close so its files unlock.
        try { using (var p = Process.GetProcessById(pid)) p.WaitForExit(30000); } catch { }
        Thread.Sleep(1000);

        try
        {
            if (Directory.Exists(pending))
            {
                foreach (var src in Directory.GetFiles(pending))
                {
                    string name = Path.GetFileName(src);
                    // Never try to overwrite the helper that is currently running.
                    if (string.Equals(name, "Updater.exe", StringComparison.OrdinalIgnoreCase)) continue;
                    string dst = Path.Combine(target, name);
                    for (int i = 0; i < 12; i++)
                    {
                        try { File.Copy(src, dst, true); break; }
                        catch { Thread.Sleep(500); }
                    }
                }
            }
        }
        catch { }

        try { if (Directory.Exists(pending)) Directory.Delete(pending, true); } catch { }
        try { if (File.Exists(exe)) Process.Start(exe); } catch { }
        return 0;
    }
}
