using Dapper;
using Microsoft.Data.Sqlite;
using PF_Bot.Core;
using PF_Bot.Routing.Callbacks;
using PF_Bot.Routing.Messages;
using PF_Tools.ProcessRunning;
using Telegram.Bot;
using Telegram.Bot.Types;

namespace PF_Bot.Telegram;

public partial class Bot
{
    public required ITelegramBotClient Client;
    public required ITelegramBotClient Client_Public; // <- to work with public file ids
    public required User Me;

    /// Lowercase bot username with "@" symbol.
    public required string Username;

    public static async Task<Bot> Create(IMessageRouter rM, ICallbackRouter rC)
    {
        Router_Message  = rM;
        Router_Callback = rC;

        var                 local = Config.TelegramLocalServer;
        var client        = local ? CreateTelegramBotClient_LOCAL () : CreateTelegramBotClient_NORMAL();
        var client_public = local ? CreateTelegramBotClient_NORMAL() : client;

        var me = await client.GetMe_AtAllCost();
        return new Bot
        {
            Client          = client,
            Client_Public   = client_public,
            Me              =     me,
            Username        = $"@{me.Username!.ToLower()}",
        };
    }

    private static ITelegramBotClient CreateTelegramBotClient_NORMAL()
    {
        var options = new TelegramBotClientOptions(Config.TelegramToken)
        {
            RetryThreshold = 300,
            RetryCount = 5,
        };

        return new TelegramBotClient(options)
        {
            Timeout = TimeSpan.FromMinutes(5),
        };
    }

    private static ITelegramBotClient CreateTelegramBotClient_LOCAL()
    {
        WTelegram.Helpers.Log = LocalServerLogger;

        DB_LoadFromFile();

        var options = new WTelegramBotClientOptions
        (
            Config.TelegramToken,
            Config.TelegramApiId,
            Config.TelegramApiHash, GetDbConnection_Memory()
        )
        {
            RetryThreshold = 300,
            RetryCount = 5,
        };

        return new WTelegramBotClient(options)
        {
            Timeout = TimeSpan.FromMinutes(10),
        };
    }

    private static void LocalServerLogger(int level, string message)
    {
        if (level is < 3 or > 5) return; // ..., warning, error, critical, .

        LogError(message);

        if (message.StartsWith("SocketException"))
        {
            Print("Перезагрузка…", ConsoleColor.Yellow);
            Thread.Sleep(TimeSpan.FromSeconds(30));

            var files = Directory.GetFiles(".", "reboot*");
            if (files.Length > 0)
            {
                var process = ProcessStarter.InitProcess(files[0], "", listen: false);
                process.StartInfo.UseShellExecute = true;
                process.Start();

                Environment.Exit(8);
            }
            else
                Print("NO REBOOT SCRIPT FOUND!", ConsoleColor.Red);
        }
    }

    // DB

    private static SqliteConnection? _con_memory;

    private static SqliteConnection GetDbConnection_File()
    {
        return new SqliteConnection($"Data Source={File_DB}");
    }
    private static SqliteConnection GetDbConnection_Memory()
    {
        return _con_memory ??= new SqliteConnection("Data Source=;Mode=Memory;Cache=Shared");
    }

    private static void DB_LoadFromFile()
    {
        if (File_DB.FileExists.Janai()) return;

        using var con_file = GetDbConnection_File();
        var       con_memo = GetDbConnection_Memory();

        con_file.Open();
        con_memo.Open();
        con_file.BackupDatabase(con_memo);
    }

    private static void DB_SaveToFile()
    {
        using var con_file = GetDbConnection_File();
        var       con_memo = GetDbConnection_Memory();

        con_file.Open();
        con_memo.Open();
        con_memo.BackupDatabase(con_file);
    }

    public static void StartLoop_DB_Backup(TimeSpan interval)
    {
        _ = Loop_DB_Backup(interval);
    }

    private static async Task Loop_DB_Backup(TimeSpan interval)
    {
        while (true)
        {
            await Task.Delay(interval);
            try
            {
                await DB_Backup();
                Log("DB CLEANUP DONE!", color: LogColor.Lime);
            }
            catch (Exception e)
            {
                LogError($"DB CLEANUP FAIL | {e.GetErrorMessage()}");
            }
        }
    }

    public static async Task DB_Backup(bool exit = false)
    {
        var   con = GetDbConnection_Memory();
        await con.OpenAsync();
        // await con.ExecuteAsync("DELETE FROM WTB_Chats");
        // await con.ExecuteAsync("DELETE FROM WTB_Users");

        DB_SaveToFile();

        if (exit) _con_memory?.Dispose();
    }
}