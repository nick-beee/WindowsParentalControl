using System.Diagnostics;
using ParentalControl.Core.Services;

/// <summary>
/// The Windows checks of telegram-menu on the PC bot: the exact command parse (task 3.1). The screens, the codes and the
/// callback data have xUnit tests in ParentalControl.Domain.Tests.
/// </summary>
static class TelegramMenuChecks
{
    public static void Run()
    {
        Console.WriteLine("\nTesting the Parent Menu of the PC bot (telegram-menu)...");
        Debug.Assert(TelegramBotService.CommandOf("/menu") == "/menu", "3.1: /menu");
        Debug.Assert(TelegramBotService.CommandOf("/Menu@SomeBot") == "/menu", "3.1: the bot name and the case do not count");
        Debug.Assert(TelegramBotService.CommandOf("/zeit 30") == "/zeit", "3.1: an argument does not count");
        Debug.Assert(TelegramBotService.CommandOf("/start\nmore") == "/start", "3.1: a new line ends the command");
        Debug.Assert(TelegramBotService.CommandOf("/menuxyz") == "/menuxyz", "3.1: a longer command is another command");
        Debug.Assert(TelegramBotService.CommandOf("menu") == "", "3.1: a text without a slash is no command");
        Console.WriteLine("  ✓ the PC bot parses the menu commands exactly");
    }
}
