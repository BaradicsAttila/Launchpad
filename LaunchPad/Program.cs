using System;
using Velopack;

namespace LaunchPad
{
	/// <summary>
	/// Saját belépési pont (a csproj StartupObject-je erre mutat), mert a Velopack-nak
	/// az app MINDEN más előtt kell futnia: ő kezeli a telepítő / frissítő / eltávolító hookokat.
	/// </summary>
	public static class Program
	{
		[STAThread]
		public static void Main(string[] args)
		{
			// Telepítéskor, frissítéskor és eltávolításkor a Velopack itt elintézi a dolgát, és kilép.
			// Normál indításnál azonnal visszatér. Ha letöltött, még fel nem rakott frissítés van, itt alkalmazza.
			VelopackApp.Build().Run();

			var app = new App();
			app.InitializeComponent();
			app.Run();
		}
	}
}
