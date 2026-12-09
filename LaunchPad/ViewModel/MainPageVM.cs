

using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.Diagnostics;
using System.Text;
using System.Windows.Controls;
using System.Windows.Threading;
using CommunityToolkit.Mvvm.ComponentModel;
using LaunchPad.Services;
using LaunchPad.View;
using Microsoft.Extensions.DependencyInjection;

namespace LaunchPad.ViewModel
{
	public partial class MainPageVM : ObservableObject
	{
		[ObservableProperty]
		private UserControl _currentPage = new HomeView();
		[ObservableProperty]
		private bool _isHomeSelected = true;
		[ObservableProperty]
		private bool _isLibrarySelected;
		[ObservableProperty]
		private bool _isStatisticsSelected;
		[ObservableProperty]
		private bool _isMacrosSelected;
		[ObservableProperty]
		private bool _isPickSelected;
		[ObservableProperty]
		private bool _isSettingsSelected;

		public ObservableCollection<object> _quickLaunchList = new ObservableCollection<object>();

		public MainPageVM()
		{
			// A kezdőoldal a Settingsből jön. A tervezőben (designer) nincs DI konténer, ott marad a Home.
			string page = "Home";
			try { page = App.ServiceProvider?.GetService<SettingsService>()?.Current.DefaultPage ?? "Home"; }
			catch { }

			switch (page)
			{
				case "Library":
					IsHomeSelected = false;
					IsLibrarySelected = true;
					break;
				case "Statistics":
					IsHomeSelected = false;
					IsStatisticsSelected = true;
					break;
			}
		}

		partial void OnIsHomeSelectedChanged(bool value)
		{
			if (value)
			{
				CurrentPage = new HomeView();
			}
		}

		partial void OnIsLibrarySelectedChanged(bool value)
		{
			if (!value) return;

			var sw = Stopwatch.StartNew();

			CurrentPage = new Library();
			Debug.WriteLine($"[Library] létrehozás: {sw.ElapsedMilliseconds} ms");

			System.Windows.Application.Current.Dispatcher.BeginInvoke(
				DispatcherPriority.ContextIdle,
				new Action(() => Debug.WriteLine($"[Library] kirajzolva: {sw.ElapsedMilliseconds} ms")));
		}

		partial void OnIsStatisticsSelectedChanged(bool value)
		{
			if (value)
			{
				CurrentPage = new Statistics();
			}
		}
		partial void OnIsPickSelectedChanged(bool value)
		{
			if (value)
			{
				CurrentPage = new PickGameView();
			}
		}
		partial void OnIsMacrosSelectedChanged(bool value)
		{
			if (value)
			{
				CurrentPage = new Macros();
			}
		}
		partial void OnIsSettingsSelectedChanged(bool value)
		{
			if (value)
			{
				CurrentPage = new Settings();
			}
		}
	}
}
