using System;

class Program
{
    static void Main()
    {
        int installed;

        try {
            CheckMicrodowsServer();

        do
        {
            installed = RunUpdateCycle();
        }
        while (installed > 0);

        Console.WriteLine("All updates are now installed ! GG MY BRO WHOOOO");
        Console.ReadKey();
        }
        catch (Exception ex)
        {
            Console.WriteLine("Error: " + ex.Message);
            Console.ReadKey();
        }
    }

    static void CheckMicrodowsServer()
    {
        Console.WriteLine("Contacting Microdows Update Server...");
        using (var client = new System.Net.Http.HttpClient())
        {
            string reponse = client.GetStringAsync("http://localhost:5232/retiled").Result;
            Console.WriteLine("Server Say : " + reponse);
        }
    }

     static int RunUpdateCycle()
    {
        Console.WriteLine("Microdows Blue: ReTiled");
        Console.WriteLine("Running on: " + Environment.OSVersion);
        Console.WriteLine("Search for updates...");

        Type sessionType = Type.GetTypeFromProgID("Microsoft.Update.Session");
        dynamic session =  Activator.CreateInstance(sessionType);
        dynamic searcher = session.CreateUpdateSearcher();
        dynamic result = searcher.Search("IsInstalled=0");

        Console.WriteLine("Result code: " + result.ResultCode);
        Console.WriteLine("Updates Found: " + result.Updates.Count);

        Type collectionType = Type.GetTypeFromProgID("Microsoft.Update.UpdateColl");
        dynamic toDownload = Activator.CreateInstance(collectionType);
        
        foreach (dynamic update in result.Updates)
        {
            Console.WriteLine("Update: " + update.Title);
            decimal sizeMb = update.MaxDownloadSize / 1024 / 1024;
            Console.WriteLine("     Size: " + sizeMb.ToString("0.00") + " MB");
            string severity = update.MsrcSeverity;
            if (string.IsNullOrEmpty(severity))
            {
                severity = "Not rated";
            }
            Console.WriteLine("     Severity: " + severity);

            if (!update.BrowseOnly)
            {
                toDownload.Add(update);
            }

        }
        Console.WriteLine("Selected updates to download: " + toDownload.Count);
        if (toDownload.Count == 0)
        {
            Console.WriteLine("No new updates found.");
            Console.ReadKey();
            return 0;
        }

        Console.WriteLine("Downloading...");
        dynamic downloader = session.CreateUpdateDownloader();
        downloader.Updates = toDownload;
        dynamic downloadResult = downloader.Download();
        Console.WriteLine("Download result: " + downloadResult.ResultCode);
        Console.WriteLine("Installing...");
        dynamic installer = session.CreateUpdateInstaller();
        installer.Updates = toDownload;
        dynamic installResult = installer.Install();
        Console.WriteLine("Install result: " + installResult.ResultCode);
        Console.WriteLine("Reboot required: " + installResult.RebootRequired);
        return toDownload.Count;
    }
    
}
