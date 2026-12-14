using Velopack;

namespace TranscrAI.WinUI;

internal static class Program
{
	[STAThread]
	private static void Main()
	{
		// Only apply the package selected at shutdown. A cached prerelease may
		// belong to a channel the user has since disabled.
		VelopackApp.Build().SetAutoApplyOnStartup(false).Run();
		XamlGeneratedProgram.XamlGeneratedMain();
	}
}
