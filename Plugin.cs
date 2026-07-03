using BepInEx;
using HarmonyLib;

namespace EL2UnitProbe
{
	[BepInPlugin(PluginGuid, PluginName, PluginVersion)]
	public sealed class Plugin : BaseUnityPlugin
	{
		public const string PluginGuid = "com.rknash.el2unitprobe";
		public const string PluginName = "EL2 Unit Probe";
		public const string PluginVersion = "0.1.0";

		private Harmony harmony;

		private void Awake()
		{
			ModLog.Initialize(Logger);
			ModLog.Info(PluginName + " " + PluginVersion + " loaded");
			ModLog.Info("Logger-only diagnostic mod loaded. Remove the DLL when finished probing.");
			ModLog.Info("Debug logging is " + (ModLog.DebugEnabled ? "enabled" : "disabled"));

			harmony = new Harmony(PluginGuid);
			PatchRegistrar.Register(harmony);
		}

		private void OnGUI()
		{
			ProbeOverlay.Draw();
		}

		private void OnDestroy()
		{
			if (harmony == null)
			{
				return;
			}

			harmony.UnpatchSelf();
			ModLog.Info("EL2 Unit Probe patches removed");
		}
	}
}
