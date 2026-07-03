using System;
using BepInEx.Logging;
using UnityEngine;

namespace EL2UnitProbe
{
	public static class ModLog
	{
		private const string Prefix = "[EL2UnitProbe] ";
		private static ManualLogSource logger;
#if !EL2UNITPROBE_DEBUG
		private static bool? debugEnabled;
#endif

		public static bool DebugEnabled
		{
			get
			{
#if EL2UNITPROBE_DEBUG
				return true;
#else
				if (!debugEnabled.HasValue)
				{
					string value = Environment.GetEnvironmentVariable("EL2UNITPROBE_DEBUG");
					debugEnabled = IsTruthy(value);
				}

				return debugEnabled.Value;
#endif
			}
		}

		public static void Initialize(ManualLogSource source)
		{
			logger = source;
#if !EL2UNITPROBE_DEBUG
			debugEnabled = null;
#endif
		}

		public static void Info(string message)
		{
			if (logger != null)
			{
				logger.LogInfo(message);
				return;
			}

			UnityEngine.Debug.Log(Prefix + message);
		}

		public static void Warn(string message)
		{
			if (logger != null)
			{
				logger.LogWarning(message);
				return;
			}

			UnityEngine.Debug.LogWarning(Prefix + message);
		}

		public static void Error(string message)
		{
			if (logger != null)
			{
				logger.LogError(message);
				return;
			}

			UnityEngine.Debug.LogError(Prefix + message);
		}

		public static void Debug(string message)
		{
			if (!DebugEnabled)
			{
				return;
			}

			Info(message);
		}

		private static bool IsTruthy(string value)
		{
			if (string.IsNullOrWhiteSpace(value))
			{
				return false;
			}

			value = value.Trim();
			return value == "1"
				|| value.Equals("true", StringComparison.OrdinalIgnoreCase)
				|| value.Equals("yes", StringComparison.OrdinalIgnoreCase)
				|| value.Equals("on", StringComparison.OrdinalIgnoreCase);
		}
	}
}
