using Dapper;
using Microsoft.Data.Sqlite;
using PF_Bot.Core;
using PF_Bot.Routing.Callbacks;
using PF_Bot.Routing.Messages;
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
        Volatile.Write(ref _reconnecting, 0);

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
        InitLocalServer();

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

    private static int _local_initialized;
    private static int _reconnecting;

    private static void InitLocalServer()
    {
        if (Interlocked.Exchange(ref _local_initialized, 1) == 1) return;

        WTelegram.Helpers.Log = (level, message) =>
        {
            if (level is > 2 and < 6) // warning, error, critical
            {
                LogError(message);
                if (message.StartsWith("SocketException TimedOut"))
                {
                    if (Interlocked.Exchange(ref _reconnecting, 1) == 1) return;

                    Print("Перезагрузка…", ConsoleColor.Yellow);
                    Thread.Sleep(TimeSpan.FromSeconds(30));

                    RestartRequested?.Invoke();
                }
            }
        };

        DB_LoadFromFile();
    }

    public static event Action? RestartRequested;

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