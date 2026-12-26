var builder = WebApplication.CreateBuilder(args);
var app = builder.Build();

app.Use(async (context, next) =>

{
    Console.WriteLine("---Request received ---");
    Console.WriteLine("Method: " + context.Request.Method);
    Console.WriteLine("Path: " + context.Request.Path);
    await next();
});

app.MapGet("/", () => "Hello World!");
app.MapGet("/retiled", () => "Microdows Blue: ReTiled update server are Still Alive & he Want You Gone");

app.Run();
