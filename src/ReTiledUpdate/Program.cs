using System;

class Program
{
    static void Main()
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
        }
        Console.ReadKey();
    }
}
