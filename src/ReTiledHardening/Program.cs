using System;
using System.Diagnostics;
using System.IO;
using Microsoft.Win32;

class Program
{
    const int VersionDurcissement = 2;

    static int Main()
    {
        RegistryKey hklm = RegistryKey.OpenBaseKey(RegistryHive.LocalMachine, RegistryView.Registry64);

        // 1. SMB1 desactive
        Lancer("dism.exe", "/online /disable-feature /featurename:SMB1Protocol /norestart");
        Ecrire(hklm, @"SYSTEM\CurrentControlSet\Services\LanmanServer\Parameters", "SMB1", 0);

        // 2. LLMNR desactive
        Ecrire(hklm, @"SOFTWARE\Policies\Microsoft\Windows NT\DNSClient", "EnableMulticast", 0);

        // 3. NetBIOS sur TCP/IP desactive (sur chaque carte reseau)
        RegistryKey interfaces = hklm.OpenSubKey(@"SYSTEM\CurrentControlSet\Services\NetBT\Parameters\Interfaces", true);
        if (interfaces != null)
        {
            foreach (string carte in interfaces.GetSubKeyNames())
            {
                RegistryKey k = interfaces.OpenSubKey(carte, true);
                k.SetValue("NetbiosOptions", 2, RegistryValueKind.DWord);
                k.Close();
            }
            interfaces.Close();
        }

        // 4. WPAD desactive (le nom "wpad" ne mene plus nulle part)
        BloquerWpad();

        // 5. Signature SMB exigee (client et serveur)
        Ecrire(hklm, @"SYSTEM\CurrentControlSet\Services\LanmanWorkstation\Parameters", "RequireSecuritySignature", 1);
        Ecrire(hklm, @"SYSTEM\CurrentControlSet\Services\LanmanServer\Parameters", "RequireSecuritySignature", 1);

        // 6. NTLMv2 uniquement
        Ecrire(hklm, @"SYSTEM\CurrentControlSet\Control\Lsa", "LmCompatibilityLevel", 5);

        // 7. Assistance a distance desactivee
        Ecrire(hklm, @"SYSTEM\CurrentControlSet\Control\Remote Assistance", "fAllowToGetHelp", 0);

        // 8. SEHOP active
        Ecrire(hklm, @"SYSTEM\CurrentControlSet\Control\Session Manager\kernel", "DisableExceptionChainValidation", 0);

        // 9. Protection LSA
        Ecrire(hklm, @"SYSTEM\CurrentControlSet\Control\Lsa", "RunAsPPL", 1);

        // 10. WDigest verrouille
        Ecrire(hklm, @"SYSTEM\CurrentControlSet\Control\SecurityProviders\WDigest", "UseLogonCredential", 0);

        // 11. DEP pour tous les programmes
        Lancer("bcdedit.exe", "/set {current} nx OptOut");

        // 12. Execution automatique coupee
        Ecrire(hklm, @"SOFTWARE\Microsoft\Windows\CurrentVersion\Policies\Explorer", "NoDriveTypeAutoRun", 255);
        Ecrire(hklm, @"SOFTWARE\Microsoft\Windows\CurrentVersion\Policies\Explorer", "NoAutorun", 1);

        // 13. Windows Script Host desactive (64 et 32 bits)
        Ecrire(hklm, @"SOFTWARE\Microsoft\Windows Script Host\Settings", "Enabled", 0);
        RegistryKey hklm32 = RegistryKey.OpenBaseKey(RegistryHive.LocalMachine, RegistryView.Registry32);
        Ecrire(hklm32, @"SOFTWARE\Microsoft\Windows Script Host\Settings", "Enabled", 0);
        hklm32.Close();

        // 14. Pack TLS : vieux protocoles coupes, TLS 1.2 force
        Protocole(hklm, "SSL 2.0", false);
        Protocole(hklm, "SSL 3.0", false);
        Protocole(hklm, "TLS 1.0", false);
        Protocole(hklm, "TLS 1.1", false);
        Protocole(hklm, "TLS 1.2", true);

        // 14b. Chiffrement 3DES coupe (SWEET32)
        Ecrire(hklm, @"SYSTEM\CurrentControlSet\Control\SecurityProviders\SCHANNEL\Ciphers\Triple DES 168", "Enabled", 0);
        Ecrire(hklm, @"SYSTEM\CurrentControlSet\Control\SecurityProviders\SCHANNEL\Ciphers\Triple DES 168/168", "Enabled", 0);

        // 15. Programmes .NET et WinHTTP en TLS 1.2 (64 et 32 bits)
        RegistryKey vue32 = RegistryKey.OpenBaseKey(RegistryHive.LocalMachine, RegistryView.Registry32);
        foreach (RegistryKey vue in new RegistryKey[] { hklm, vue32 })
        {
            foreach (string net in new string[] { "v2.0.50727", "v4.0.30319" })
            {
                Ecrire(vue, @"SOFTWARE\Microsoft\.NETFramework\" + net, "SchUseStrongCrypto", 1);
                Ecrire(vue, @"SOFTWARE\Microsoft\.NETFramework\" + net, "SystemDefaultTlsVersions", 1);
            }
            Ecrire(vue, @"SOFTWARE\Microsoft\Windows\CurrentVersion\Internet Settings\WinHttp", "DefaultSecureProtocols", 0x800);
        }
        vue32.Close();

        // Marqueur pour la regle de detection de WPP
        Ecrire(hklm, @"SOFTWARE\Microdows\ReTiled\Durcissement", "Version", VersionDurcissement);
        hklm.Close();

        Console.WriteLine("Durcissement ReTiled v" + VersionDurcissement + " applique. Redemarrage necessaire.");
        return 3010;
    }

    static void Ecrire(RegistryKey racine, string chemin, string nom, int valeur)
    {
        RegistryKey k = racine.CreateSubKey(chemin);
        k.SetValue(nom, valeur, RegistryValueKind.DWord);
        k.Close();
    }

    static void Protocole(RegistryKey hklm, string nom, bool actif)
    {
        foreach (string cote in new string[] { "Client", "Server" })
        {
            string chemin = @"SYSTEM\CurrentControlSet\Control\SecurityProviders\SCHANNEL\Protocols\" + nom + "\\" + cote;
            Ecrire(hklm, chemin, "Enabled", actif ? 1 : 0);
            Ecrire(hklm, chemin, "DisabledByDefault", actif ? 0 : 1);
        }
    }

    static string Systeme(string programme)
    {
        string windows = Environment.GetFolderPath(Environment.SpecialFolder.Windows);
        string dossier = Environment.Is64BitOperatingSystem && !Environment.Is64BitProcess
            ? "Sysnative" : "System32";
        return Path.Combine(windows, dossier, programme);
    }

    static void Lancer(string programme, string arguments)
    {
        ProcessStartInfo info = new ProcessStartInfo(Systeme(programme), arguments);
        info.UseShellExecute = false;
        info.CreateNoWindow = true;
        Process p = Process.Start(info);
        p.WaitForExit();
    }

    static void BloquerWpad()
    {
        string hosts = Path.Combine(Systeme(@"drivers\etc"), "hosts");
        string contenu = File.Exists(hosts) ? File.ReadAllText(hosts) : "";
        if (contenu.IndexOf("ReTiled WPAD", StringComparison.OrdinalIgnoreCase) >= 0) return;
        File.AppendAllText(hosts, "\r\n# ReTiled WPAD\r\n255.255.255.255 wpad\r\n");
    }
}
