using PF_Bot.Core;
using PF_Bot.Features_Aux.Settings.Core;
using PF_Bot.Features_Main.Text.Core;
using PF_Tools.FFMpeg;
using PF_Tools.ProcessRunning;
using Telegram.Bot.Types;

namespace PF_Bot.Routing.Messages.Commands;

public abstract class CommandHandler
{
    protected static Bot Bot => App.Bot;

    // CONTEXT

    protected CommandContext Context { get; set; } = null!;

    protected MessageOrigin Origin => Context.Origin;

    protected Message Message  => Context.Message;
    protected long    Chat     => Context.Chat;
    protected string  Title    => Context.Title;
    protected string  Command  => Context.Command;
    protected string  Options  => Context.Options ?? "";
    protected string? Args     => Context.Args;

    protected      FilePath ? Input   => Context.Input;
    protected List<FilePath>? Output  => Context.Output;

    protected ChatSettings Data     => Context.Settings;
    protected ChatSettings Settings => Context.Settings;
    protected Copypaster   Baka     => Context.Baka;

    [Flags]
    protected enum    CommandRequirements
    {
        None      = 0,
        KnownChat = 1, // chat has to be in chat list
        BotAdmin  = 2, // user has to be a bot admin (defined in config)
    }

    protected virtual CommandRequirements Requirements { get; } = CommandRequirements.None;

    private bool CommandShouldBeHandled()
    {
        if (Requirements == CommandRequirements.None) return true;

        if (Requirements.HasFlag(CommandRequirements.KnownChat))
        {
            if (ChatManager.Knowns(Chat).Janai())
            {
                Deny(DenyReason.ONLY_KNOWN_CHATS);
                return false;
            }
        }

        if (Requirements.HasFlag(CommandRequirements.BotAdmin))
        {
            if (Message.SenderIsBotAdmin().Janai())
            {
                Deny(DenyReason.ONLY_BOT_ADMINS);
                return false;
            }
        }

        return true;
    }

    // HANDLE

    public async Task Handle(CommandContext context)
    {
        Context = context;
        try
        {
            if (CommandShouldBeHandled())
            {
                await Handle_Internal();
            }
        }
        catch (Exception e)
        {
            HandleError(e);
        }
        finally
        {
            Log();
            Reset();
        }
    }

    // HANDLE INTERNALS

    protected abstract Task Handle_Internal();

    protected int MessageToEdit { get; set; }

    private HandlingStatus Status { get; set; } = HandlingStatus.OK;

    protected void SetBadStatus() =>
        Status = HandlingStatus.BAD;

    protected void SendBadNews(string message)
    {
        Status = HandlingStatus.BAD;
        Bot.SendMessage(Origin, message);
    }

    protected void SendManual(string manual)
    {
        Status = HandlingStatus.MAN;
        Bot.SendMessage(Origin, manual);
    }

    protected enum DenyReason
    {
        ONLY_BOT_ADMINS,
        ONLY_CHAT_ADMINS,
        ONLY_KNOWN_CHATS,
        ONLY_GROUPS,
    }

    protected void Deny(DenyReason reason)
    {
        Status = HandlingStatus.DENY;
        switch (reason)
        {
            case DenyReason.ONLY_BOT_ADMINS:
                if (Chat.ChatIsPrivate())
                    Bot.SendMessage(Origin, FORBIDDEN.PickAny());
                break;
            case DenyReason.ONLY_CHAT_ADMINS:
                // (message is already sent)
                break;
            case DenyReason.ONLY_GROUPS:
                Bot.SendMessage(Origin, GROUPS_ONLY_COMAND);
                break;
            case DenyReason.ONLY_KNOWN_CHATS:
                if (Chat.ChatIsPrivate() || Context.BotMentioned)
                    Bot.SendMessage(Origin, WITLESS_ONLY_COMAND.Format(Bot.Username));
                break;
        }
    }

    protected void DeleteAny_MessageToEdit()
    {
        if (MessageToEdit == 0) return;

        Bot.DeleteMessageAsync(Chat, MessageToEdit);
        MessageToEdit = 0;
    }

    protected void SendFile(FilePath output, MediaType type, string? name = null)
    {
        if (Output != null)
            Output.Add(output);
        else
        {
            var meta = type is MediaType.Video or MediaType.Anime
                ? GetVideoMetadata(output)
                : null;

            try
            {
                using var stream = File.OpenRead(output);
                var file = InputFile.FromStream(stream, name);
                switch (type)
                {
                    case MediaType.Photo: Bot.SendPhoto     (Origin, file); break;
                    case MediaType.Stick: Bot.SendSticker   (Origin, file); break;
                    case MediaType.Audio: Bot.SendAudio     (Origin, file); break;
                    case MediaType.Anime: Bot.SendAnimation (Origin, file, meta); break;
                    case MediaType.Video: Bot.SendAnimation (Origin, file, meta); break;
                    case MediaType.Round: Bot.SendVideoNote (Origin, file); break;
                    case MediaType.Voice: Bot.SendVoice     (Origin, file); break;
                    case MediaType.Other: Bot.SendDocument  (Origin, file); break;
                }
            }
            finally
            {
                meta?.Stream.Dispose();
            }
        }
    }

    private static VideoMetadata? GetVideoMetadata(FilePath output)
    {
        // 10MB+ videos are sent w/o metadata

        if (output.FileSizeInBytes < 10 * 1024 * 1024) return null;

        try
        {
            LogDebug("GENERATING METADATA...");

            var thumb = Dir_Temp
                .EnsureDirectoryExist()
                .Combine($"{output.FileNameWithoutExtension}-thumb-{Desert.GetSand()}.jpg");

            var options = FFMpeg.OutputOptions()
                .VF(@"select=eq(n\,0),scale=320:320:force_original_aspect_ratio=decrease")
                .Options("-frames:v 1 -q:v 5");
            FFMpeg.Command(output, thumb, options).FFMpeg_Run().Wait();

            var stream = File.OpenRead(thumb);
            var file   = InputFile.FromStream(stream);

            var video = FFProbe.Analyze(output).Result.GetPrimaryVideoStream();
            LogDebug("DONE!");
            return new VideoMetadata(stream, file, video?.Width, video?.Height, (int?)video?.Duration);
        }
        catch (Exception e)
        {
            LogError($"CAN'T GENERATE METADATA | {e.GetErrorMessage()}");
            return null;
        }
    }

    // ERROR / LOGGING

    private void HandleError(Exception exception)
    {
        Status = HandlingStatus.FAIL;

        if (MessageToEdit > 0)
            Bot.EditMessage(Chat, MessageToEdit, GetSillyErrorMessage());

        if (exception is ProcessException e)
        {
            Unluckies.HandleProcessException(e, Context);
        }
        else if (exception is not FileTooBigException)
        {
            if (MessageToEdit == 0)
                Bot.SendMessage(Origin, GetSillyErrorMessage());

            Unluckies.Handle(exception, Context, $"COMMAND H. | {Title}");
        }
    }

    private void Log()
    {
        var normal = Context.Mode == CommandMode.NORMAL;
        if (normal) BigBrother.LogCommand(Chat, Status, Message, Context.Text);
        else        BigBrother.LogAuto   (Chat, Status, Message, GetAutoType(), GetAutoId(), $"/{Command}{Options} {Args}");
    }

    private string GetAutoId()
    {
        return Desert.TurnIntoSand(Message.GetHashCode_Binary());
    }

    private AutoType GetAutoType() =>
        Context.Mode == CommandMode.AUTO ? AutoType.AUTO :
        Context.Mode == CommandMode.PIPE ? AutoType.PIPE :
        throw new UnexpectedException("ONLY AUTO & PIPE MODE EXPECTED");

    private void Reset()
    {
        Status = HandlingStatus.OK;
        MessageToEdit = 0;
    }
}