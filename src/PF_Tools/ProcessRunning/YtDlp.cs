namespace PF_Tools.ProcessRunning;

public static class YtDlp
{
    /// Set this to an actual path before using.
    public static FilePath File_Cookies
    {
        set => ARGS_DEFAULT
            = "--no-mtime "
            + "--no-warnings "
            + $"--cookies \"{Path.GetFullPath(value.Value)}\" "
            + "--js-runtime node ";
         // + "--extractor-args \"youtube:player_js_version=actual\" ";
    }

    public static string ARGS_DEFAULT = null!;

    private const int MIN_HOURS_BEFORE_UPDATES = 8;

    /// If the process fails, updates yt-dlp and tries once more.
    /// <br/> WARNING! Run only in a temporary directory - it can be deleted during retry!
    public static async Task Run(string args, FilePath directory, bool firstTime = true)
    {
        using var memory = new MemoryStream();

        var processResult = await ProcessRunner.Run_WithEcho(YT_DLP, args, directory);
        if (processResult.Failure)
        {
            if (firstTime && TimeToUpdate)
            {
                var updated = await Update();
                if (updated)
                {
                    // todo test if deletion is nesessary
                    directory
                        .DeleteDirectory(recursive: true)
                        .EnsureDirectoryExist();

                    await Run(args, directory, firstTime: false);

                    return;
                }
            }

            throw new ProcessException(YT_DLP, processResult);
        }
    }

    private static readonly SemaphoreSlim _update_lock = new(1, 1);

    private static DateTime             LastUpdate;
    private static bool TimeToUpdate => LastUpdate.HappenedWithinLast(TimeSpan.FromHours(MIN_HOURS_BEFORE_UPDATES)) == false;

    private static async Task<bool> Update()
    {
        await _update_lock.WaitAsync();
        try
        {
            // https://github.com/yt-dlp/yt-dlp/issues/16917

            var win8 = Environment.OSVersion is { Platform: PlatformID.Win32NT, Version.Major: < 10 };
            var task = win8
                ? Update_Win8()
                : Update_ToNightly();
            await task;

            LastUpdate = DateTime.Now;

            return task.Result;
        }
        finally
        {
            _update_lock.Release();
        }
    }

    private static readonly Regex
        _r_new_version_url = new(@"<a class=""dlg-btn dlg-btn--primary"" href=""(\S+)""", RegexOptions.Compiled);

    private static async Task<bool> Update_Win8()
    {
        LogDebug("YT-DLP [WIN8] UPDATING");
        var processResult = await ProcessRunner.Run("where.exe", "yt-dlp");
        if (processResult.Failure) throw new ProcessException(YT_DLP, processResult);

        var path = processResult.Output.First(x => x.Kind == ProcessOutputKind.Output).Line!;
        var temp = $"{path}~";
        LogDebug($"YT-DLP [WIN8] TOOL LOCATED >> {path}");

        const string
            sketchy_site = "https://www.free-codecs.com/",
            sketchy_page = $"{sketchy_site}yt-dlp_download.htm";

        using var client = HttpClientFactory.CreateClient();
        var html = await client.GetStringAsync(sketchy_page);
        LogDebug("YT-DLP [WIN8] PAGE DOWNLOADED");

        var match = _r_new_version_url.Match(html);
        var download_route = match.Groups[1].Value;
        var url = $"{sketchy_site}{download_route.Replace("&amp;", "&")}";
        LogDebug($"YT-DLP [WIN8] URL  EXTRACTED >> {url}");

        await client.DownloadFileAsync(url, temp);
        File.Move(temp, path, overwrite: true);
        LogDebug("YT-DLP [WIN8] FILE DOWNLOADED");

        return true;
    }

    private static async Task<bool> Update_ToNightly()
    {
        var processResult = await ProcessRunner.Run_WithEcho(YT_DLP, "--update-to nightly");
        if (processResult.Failure) throw new ProcessException(YT_DLP, processResult);

        return processResult.Output.Any(x => x.Line != null && x.Line.Contains("Updated yt-dlp"));
    }
}
