using ParentalControl.Server.Admin;
using ParentalControl.Server.Data;
using ParentalControl.Server.Hosting;

// The Policy Server (central-policy-server). Without arguments it runs the web server.
// "reset-admin" (the image wraps it as "pcserver reset-admin") writes a new Setup Token, deletes the TOTP secret and ends
// all Admin Sessions, then it stops. It needs only the data folder, so it works while the server runs.
if (args.Length > 0 && args[0] == "reset-admin")
{
    var configuration = new ConfigurationBuilder().AddEnvironmentVariables().Build();
    var options = ServerOptions.From(configuration);
    var database = new ServerDatabase(options);
    database.Initialize();
    ServerAdminAccess.ResetAdmin(database, TimeProvider.System, new ConsoleSetupTokenSink(options));
    Console.WriteLine("The sign-in is reset. All Admin Sessions ended.");
    return 0;
}
if (args.Length > 0 && !args[0].StartsWith('-'))
{
    Console.Error.WriteLine($"Unknown command '{args[0]}'. Known commands: reset-admin.");
    return 2;
}

ServerApp.Build(args).Run();
return 0;
