using PF_Bot.Commands.Admin.Fun.Core;
using PF_Bot.Routing.Messages.Commands;

namespace PF_Bot.Commands.Admin.Fun;

public class Spam : CommandHandlerBlocking_Admin
{
    protected override void Run()
    {
        var messageId = Message.ReplyToMessage is { } reply ? reply.Id : -1;

        var textProvided = Args is not null;
        var copyProvided = messageId >= 0;

        if (!textProvided && !copyProvided)
        {
            SendManual(MANUAL);
            return;
        }

        var request = ChatSelector.ParseOptions(Options);
        var bakas   = ChatSelector.GetChats(request);

        var fromChat = Chat;
        var text     = Args!;

        Bot.SendMessage(Origin, $"Spamming to {bakas.Count} chats… 🤭");

        Action<long> deliverSpam = textProvided
            ? chat => Bot.SendMessage(chat, text, preview: true)
            : chat => Bot.CopyMessage(chat, fromChat, messageId);

        Task.Run(() =>
        {
            foreach (var chat in bakas)
            {
                deliverSpam(chat);
                LogSpam(chat);
            }

            Bot.ReactAsync(fromChat, Message.Id, DONE_REACTIONS.PickAny());
        });
    }

    private static void LogSpam(long chat) => Log($"SPAM >> {chat}", LogLevel.Info, LogColor.Yellow);

    private const string MANUAL =
        $"""
         <code>/spam[g/p/a~D/s~B]? [text|message]</code>

         {CHAT_FILTERS_MANUAL}
         """;
}