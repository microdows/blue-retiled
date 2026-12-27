using System.IO;

class Program
{
    static int Main()
    {
        Directory.CreateDirectory(@"C:\Microdows");
        File.WriteAllText(@"C:\Microdows\test.txt", "Microdows Update installee !");
        return 0;
    }
}