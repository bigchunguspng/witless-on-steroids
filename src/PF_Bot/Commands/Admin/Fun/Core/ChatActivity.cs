using System.Collections.Concurrent;
using System.Runtime.CompilerServices;
using System.Text;
using PF_Bot.Features_Aux.Packs;
using PF_Bot.Features_Aux.Settings.Core;

namespace PF_Bot.Commands.Admin.Fun.Core;

public static class ChatActivity
{
    private static readonly ConcurrentDictionary<long, DateTime> _lastActivity_byChat;

    public static DateTime Get(long chat)
    {
        return _lastActivity_byChat.GetValueOrDefault(chat, DateTime.MinValue);
    }

    public static void Bump(long chat)
    {
        _lastActivity_byChat[chat] = DateTime.Now;
    }

    static ChatActivity() // LOAD
    {
        _lastActivity_byChat = new ConcurrentDictionary<long, DateTime>();

        if (File_Activity.FileExists)
        {
            using var fs = new FileStream(File_Activity, FileMode.Open, FileAccess.Read, FileShare.Read);
            using var reader = new BinaryReader(fs, Encoding.UTF8, leaveOpen: true);

            var count = reader.ReadInt32();
            reader.BaseStream.Position = 16;
            for (var i = 0; i < count; i++)
            {
                var chat  = reader.ReadInt64();
                var ticks = reader.ReadInt64();
                _lastActivity_byChat[chat] = new DateTime(ticks);
            }
        }
        else
        {
            var now = DateTime.Now;
            ChatManager.Chats.ForEachKey(chat =>
            {
                var path = PackManager.GetPackPath(chat);
                _lastActivity_byChat[chat] = path.FileExists ? new FileInfo(path).LastWriteTime : now;
            });
        }
    }

    public static void StartLoop_Save(TimeSpan interval)
    {
        _ = Loop_Save(interval);
    }

    private static async Task Loop_Save(TimeSpan interval)
    {
        while (true)
        {
            await Task.Delay(interval);
            try
            {
                Save();
            }
            catch (Exception e)
            {
                LogError($"SAVE CHAT ACTIVITY FAIL | {e.GetErrorMessage()}");
            }
        }
    }

    [MethodImpl(MethodImplOptions.Synchronized)]
    public static void Save()
    {
        using var fs = new FileStream(File_Activity, FileMode.Create, FileAccess.Write, FileShare.None);
        using var writer = new BinaryWriter(fs, Encoding.UTF8, leaveOpen: true);

        writer.Write(_lastActivity_byChat.Count);
        writer.BaseStream.Position = 16;
        foreach (var (chat, date) in _lastActivity_byChat)
        {
            writer.Write(chat);
            writer.Write(date.Ticks);
        }
    }
}