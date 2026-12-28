using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;

class Program
{
    static int Main()
    {
        string windows = Environment.GetFolderPath(Environment.SpecialFolder.Windows);
        string system32 = Environment.Is64BitOperatingSystem && !Environment.Is64BitProcess
            ? Path.Combine(windows, "Sysnative")
            : Path.Combine(windows, "System32");

        List<string> lignes = new List<string>();
        lignes.Add("Dossier;Fichier;Version");
        Inventorier(system32, "System32", lignes);
        Inventorier(Path.Combine(system32, "drivers"), "drivers", lignes);
        Inventorier(windows, "Windows", lignes);
        string syswow64 = Path.Combine(windows, "SysWOW64");
        if (Directory.Exists(syswow64))
            Inventorier(syswow64, "SysWOW64", lignes);

        string sortie = Path.Combine(AppDomain.CurrentDomain.BaseDirectory,
            "inventaire-" + Environment.MachineName + ".csv");
        File.WriteAllLines(sortie, lignes);
        Console.WriteLine((lignes.Count - 1) + " fichiers inventories dans " + sortie);
        return 0;
    }

    static void Inventorier(string dossier, string nom, List<string> lignes)
    {
        foreach (string fichier in Directory.GetFiles(dossier))
        {
            string ext = Path.GetExtension(fichier).ToLowerInvariant();
            if (ext != ".dll" && ext != ".exe" && ext != ".sys") continue;

            FileVersionInfo info = FileVersionInfo.GetVersionInfo(fichier);
            string version = info.FileMajorPart + "." + info.FileMinorPart + "."
                           + info.FileBuildPart + "." + info.FilePrivatePart;
            lignes.Add(nom + ";" + Path.GetFileName(fichier) + ";" + version);
        }
    }
}
