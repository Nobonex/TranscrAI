using Velopack;

namespace TranscrAI.WinUI;

internal static class Program
{
	[STAThread]
	private static void Main(string[] args)
	{
		if (args is ["--voxtral", var model])
		{
			Environment.ExitCode = Services.VoxtralWorker.Run(model);
			return;
		}

		// In stdio mode stdout belongs exclusively to the MCP transport. Do not
		// launch WinUI, run updates or start any recording or model services.
		if (args is ["--mcp"])
		{
			Services.NotebookMcp.RunAsync(new Services.NotebookStore(FileSystem.AppDataDirectory)).GetAwaiter().GetResult();
			return;
		}

		// Only apply the package selected at shutdown. A cached prerelease may
		// belong to a channel the user has since disabled.
		VelopackApp.Build().SetAutoApplyOnStartup(false).Run();
		// WebView2 otherwise writes its profile next to the executable. That
		// directory can be read-only or replaced in full during an update.
		if (string.IsNullOrEmpty(Environment.GetEnvironmentVariable("WEBVIEW2_USER_DATA_FOLDER")))
			Environment.SetEnvironmentVariable("WEBVIEW2_USER_DATA_FOLDER", Path.Combine(FileSystem.CacheDirectory, "NoteEditor"));
		XamlGeneratedProgram.XamlGeneratedMain();
	}
}
