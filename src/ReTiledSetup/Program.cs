using System;
using System.IO;
using System.Security.Cryptography.X509Certificates;
using System.Diagnostics;
using Microsoft.Win32;

class Program
{
    static int Main()
    {
        string chemin = Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "Microdows.cer");
        X509Certificate2 cert = new X509Certificate2(chemin);

        AjouterCertificat(cert, StoreName.Root);
        AjouterCertificat(cert, StoreName.TrustedPublisher);
        Console.WriteLine("Certificat Microdows installe.");

        ConfigurerWindowsUpdate();
        Console.WriteLine("Windows Update branche sur le serveur ReTiled.");

        return 0;
    }

    static void AjouterCertificat(X509Certificate2 cert, StoreName magasin)
    {
        X509Store store = new X509Store(magasin, StoreLocation.LocalMachine);
        store.Open(OpenFlags.ReadWrite);
        store.Add(cert);
        store.Close();
    }

    static void ConfigurerWindowsUpdate()
    {
        string serveur = "http://192.168.1.62:8530";

        RegistryKey hklm = RegistryKey.OpenBaseKey(RegistryHive.LocalMachine, RegistryView.Registry64);

        RegistryKey wu = hklm.CreateSubKey(@"SOFTWARE\Policies\Microsoft\Windows\WindowsUpdate");
        wu.SetValue("WUServer", serveur, RegistryValueKind.String);
        wu.SetValue("WUStatusServer", serveur, RegistryValueKind.String);
        wu.SetValue("AcceptTrustedPublisherCerts", 1, RegistryValueKind.DWord);
        wu.Close();

        RegistryKey au = hklm.CreateSubKey(@"SOFTWARE\Policies\Microsoft\Windows\WindowsUpdate\AU");
        au.SetValue("UseWUServer", 1, RegistryValueKind.DWord);
        au.Close();

        hklm.Close();

        Lancer("net", "stop wuauserv");
        Lancer("net", "start wuauserv");
    }

    static void Lancer(string programme, string arguments)
    {
        ProcessStartInfo info = new ProcessStartInfo(programme, arguments);
        info.UseShellExecute = false;
        info.CreateNoWindow = true;
        Process p = Process.Start(info);
        p.WaitForExit();
    }
}