var builder = WebApplication.CreateBuilder(args);
var app = builder.Build();
app.Urls.Add("http://0.0.0.0:5232");

app.Use(async (context, next) =>

{
    Console.WriteLine("---Request received ---");
    Console.WriteLine("Method: " + context.Request.Method);
    Console.WriteLine("Path: " + context.Request.Path);

    context.Request.EnableBuffering();
    using (var reader = new System.IO.StreamReader(context.Request.Body, System.Text.Encoding.UTF8, true, 1024, true))
    {
        String body = await reader.ReadToEndAsync();
        if (!string.IsNullOrEmpty(body))
        {
            Console.WriteLine("Body: ");
            Console.WriteLine(body);
        }
        context.Request.Body.Position = 0;
    }
    await next();
});

app.MapGet("/", () => "Hello World!");
app.MapGet("/retiled", () => "Microdows Blue: ReTiled update server are Still Alive & he Want You Gone");
app.MapMethods("/selfupdate/wuident.cab", new[] { "GET", "HEAD" }, () =>
{
    Console.WriteLine(">>> Dude Windows Update asked for wuident.cab");
    return Results.File(Path.Combine(Directory.GetCurrentDirectory(), "wuident.cab"), "application/vnd.ms-cab-compressed");
});

app.Run();
