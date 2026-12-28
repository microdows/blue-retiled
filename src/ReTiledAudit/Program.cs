using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;

class Program
{
    static readonly string[] Exclus =
        { "WinSxS", "SoftwareDistribution", "Installer", "Temp", "Prefetch", "Logs", "servicing" };

    static int Main()
    {
        string windows = Environment.GetFolderPath(Environment.SpecialFolder.Windows);
        bool redirige = Environment.Is64BitOperatingSystem && !Environment.Is64BitProcess;

        List<string> lignes = new List<string>();
        lignes.Add("Dossier;Fichier;Version");
        Parcourir(windows, "", windows, redirige, lignes);

        string sortie = Path.Combine(AppDomain.CurrentDomain.BaseDirectory,
            "inventaire-" + Environment.MachineName + ".csv");
        File.WriteAllLines(sortie, lignes);
        Console.WriteLine((lignes.Count - 1) + " fichiers inventories dans " + sortie);
        return 0;
    }

    static void Parcourir(string dossier, string relatif, string windows, bool redirige, List<string> lignes)
    {
        string[] fichiers;
        string[] sousDossiers;
        try
        {
            fichiers = Directory.GetFiles(dossier);
            sousDossiers = Directory.GetDirectories(dossier);
        }
        catch (UnauthorizedAccessException) { return; }
        catch (IOException) { return; }

        string nomDossier = relatif == "" ? "Windows" : relatif;
        foreach (string fichier in fichiers)
        {
            string ext = Path.GetExtension(fichier).ToLowerInvariant();
            if (ext != ".dll" && ext != ".exe" && ext != ".sys") continue;

            try
            {
                FileVersionInfo info = FileVersionInfo.GetVersionInfo(fichier);
                string version = info.FileMajorPart + "." + info.FileMinorPart + "."
                               + info.FileBuildPart + "." + info.FilePrivatePart;
                lignes.Add(nomDossier + ";" + Path.GetFileName(fichier) + ";" + version);
            }
            catch (Exception) { }
        }

        foreach (string sous in sousDossiers)
        {
            string nom = Path.GetFileName(sous);
            if (relatif == "" && EstExclu(nom)) continue;
            if (relatif.Equals("System32", StringComparison.OrdinalIgnoreCase)
                && nom.Equals("DriverStore", StringComparison.OrdinalIgnoreCase)) continue;
            if ((new DirectoryInfo(sous).Attributes & FileAttributes.ReparsePoint) != 0) continue;

            string chemin = sous;
            if (redirige && relatif == "" && nom.Equals("System32", StringComparison.OrdinalIgnoreCase))
                chemin = Path.Combine(windows, "Sysnative");

            string rel = relatif == "" ? nom : relatif + "\\" + nom;
            if (relatif == "") Console.WriteLine("Analyse de " + rel + "...");
            Parcourir(chemin, rel, windows, redirige, lignes);
        }
    }

    static bool EstExclu(string nom)
    {
        foreach (string e in Exclus)
            if (e.Equals(nom, StringComparison.OrdinalIgnoreCase)) return true;
        return false;
    }
}
