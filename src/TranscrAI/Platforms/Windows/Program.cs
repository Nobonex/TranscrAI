using Velopack;

namespace TranscrAI.WinUI;

internal static class Program
{
	[STAThread]
	private static void Main()
	{
		VelopackApp.Build().Run();
		XamlGeneratedProgram.XamlGeneratedMain();
	}
}
