using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using System.Runtime.CompilerServices;
using System.Text;
using System.Text.RegularExpressions;
using HarmonyLib;

namespace EL2UnitProbe
{
	public static class PatchRegistrar
	{
		private const bool DEBUG_DEEP_DUMP = false;

		public static bool EnableExperimentalHealthPatches = false;
		public static string FocusClientId = "";
		public static bool LogOnlyHumanArmies = true;
		public static bool DebugLogAllArmies = false;
		public static int FocusEmpireIndex = 0;

		private static readonly object SnapshotLock = new object();
		private static readonly Dictionary<string, MovementSnapshot> MovementSnapshots = new Dictionary<string, MovementSnapshot>();
		private static readonly Dictionary<string, OwnershipInfo> OwnershipByArmyKey = new Dictionary<string, OwnershipInfo>();
		private static readonly Dictionary<string, ArmyCacheEntry> ArmyCacheByClientId = new Dictionary<string, ArmyCacheEntry>();
		private static readonly HashSet<string> LoggedMutableMovementHints = new HashSet<string>();

		private static readonly string[] BlockedNamespacePrefixes =
		{
			"Epic.",
			"Unity.",
			"UnityEngine.",
			"System.",
			"Microsoft.",
			"MonoMod.",
			"HarmonyLib.",
			"BepInEx."
		};

		private static readonly string[] HealthCandidateParts =
		{
			"Unit",
			"Army",
			"Health",
			"HitPoint",
			"HitPoints",
			"Damage",
			"Wound",
			"Heal"
		};

		private static readonly string[] StrongHealthMethodParts =
		{
			"TakeDamage",
			"ApplyDamage",
			"Heal",
			"RestoreHealth",
			"LoseHealth"
		};

		private static readonly string[] MovementMemberNames =
		{
			"Id",
			"ArmyId",
			"clientId",
			"ClientId",
			"CurrentTile",
			"CurrentTileIndex",
			"currentTile",
			"currentTileIndex",
			"DestinationTile",
			"DestinationTileIndex",
			"destinationTile",
			"destinationTileIndex",
			"newArmyTileIndex",
			"NewArmyTileIndex",
			"numberOfTiles",
			"NumberOfTiles",
			"AStarResults",
			"aStarResults",
			"Path",
			"path"
		};

		private static readonly string[] OwnershipNameParts =
		{
			"Empire",
			"Owner",
			"Controller",
			"Player",
			"Faction",
			"MajorEmpire",
			"MinorEmpire",
			"Department",
			"Affiliation"
		};

		public static void Register(Harmony harmony)
		{
			if (harmony == null)
			{
				ModLog.Error("Cannot register patches: Harmony instance is null");
				return;
			}

			PatchMovementMethods(harmony);
			ModLog.Info("Startup health scanner disabled");
		}

		private static void PatchMovementMethods(Harmony harmony)
		{
			PatchNamedMethods(harmony, "Amplitude.Mercury.Simulation.DepartmentOfTransportation", "MoveArmyTo", true, true, "Movement");
			PatchNamedMethods(harmony, "Amplitude.Mercury.Simulation.DepartmentOfTransportation", "ExecuteMovement", true, true, "Movement");
			PatchNamedMethods(harmony, "Amplitude.Mercury.Simulation.ArmyGoToAction", "ExecuteNextMoveInstruction", true, true, "Movement");
		}

		private static void PatchNamedMethods(Harmony harmony, string typeName, string methodName, bool prefix, bool postfix, string category)
		{
			try
			{
				Type type = AccessTools.TypeByName(typeName);
				if (type == null)
				{
					ModLog.Error("Patch target type not found: " + typeName);
					return;
				}

				List<MethodInfo> methods = GetPatchableMethods(type)
					.Where(method => method.Name == methodName)
					.ToList();

				if (methods.Count == 0)
				{
					ModLog.Error("Patch target method not found: " + typeName + "." + methodName);
					return;
				}

				foreach (MethodInfo method in methods)
				{
					PatchMethod(harmony, method, prefix, postfix, category);
				}
			}
			catch (Exception ex)
			{
				ModLog.Error("Failed while patching " + typeName + "." + methodName + ": " + ex);
			}
		}

		private static void ScanAndPatchHealthMethods(Harmony harmony)
		{
			ModLog.Info("Scanning loaded assemblies for unit/army/health/damage method candidates");

			int candidateCount = 0;
			int patchedCount = 0;
			HashSet<string> seen = new HashSet<string>();

			foreach (Assembly assembly in AppDomain.CurrentDomain.GetAssemblies())
			{
				if (!ShouldScanAssembly(assembly))
				{
					continue;
				}

				foreach (Type type in SafeGetTypes(assembly))
				{
					if (type == null)
					{
						continue;
					}

					foreach (MethodInfo method in GetPatchableMethods(type))
					{
						string fullName = FormatMethod(method);
						if (!seen.Add(fullName) || !IsHealthCandidate(method))
						{
							continue;
						}

						candidateCount++;
						ModLog.Info("Health candidate: " + fullName);

						if (!EnableExperimentalHealthPatches)
						{
							continue;
						}

						if (!IsStrongHealthPatchTarget(method) || !IsExperimentalHealthPatchTarget(method))
						{
							continue;
						}

						if (PatchMethod(harmony, method, true, true, "Health"))
						{
							patchedCount++;
						}
					}
				}
			}

			ModLog.Info("Health scan complete. Candidates logged: " + candidateCount + ". Strong methods patched: " + patchedCount);
		}

		private static bool PatchMethod(Harmony harmony, MethodInfo method, bool prefix, bool postfix, string category)
		{
			try
			{
				if (method == null)
				{
					return false;
				}

				if (!IsSafePatchTarget(method))
				{
					ModLog.Warn("Skipping unsafe " + category.ToLowerInvariant() + " patch target: " + FormatMethod(method));
					return false;
				}

				HarmonyMethod prefixMethod = null;
				HarmonyMethod postfixMethod = null;

				if (prefix)
				{
					MethodInfo patch = typeof(PatchRegistrar).GetMethod(category + "Prefix", BindingFlags.Static | BindingFlags.NonPublic);
					if (patch == null)
					{
						ModLog.Error("Missing prefix patch method for category: " + category);
						return false;
					}

					prefixMethod = new HarmonyMethod(patch);
				}

				if (postfix)
				{
					MethodInfo patch = typeof(PatchRegistrar).GetMethod(category + "Postfix", BindingFlags.Static | BindingFlags.NonPublic);
					if (patch == null)
					{
						ModLog.Error("Missing postfix patch method for category: " + category);
						return false;
					}

					postfixMethod = new HarmonyMethod(patch);
				}

				harmony.Patch(method, prefixMethod, postfixMethod);
				ModLog.Info("Patched " + category.ToLowerInvariant() + " method: " + FormatMethod(method));
				return true;
			}
			catch (Exception ex)
			{
				ModLog.Error("Failed to patch " + category.ToLowerInvariant() + " method " + FormatMethod(method) + ": " + ex);
				return false;
			}
		}

		private static void MovementPrefix(MethodBase __originalMethod, object __instance, object[] __args)
		{
			CaptureMovementSnapshot(__originalMethod, __instance, __args);
			LogMovementPatchFire("Movement prefix", __originalMethod, __instance, __args);
		}

		private static void MovementPostfix(MethodBase __originalMethod, object __instance, object[] __args)
		{
			LogMovementDiff(__originalMethod, __instance, __args);
			LogMovementPatchFire("Movement postfix", __originalMethod, __instance, __args);
		}

		private static void HealthPrefix(MethodBase __originalMethod, object __instance, object[] __args)
		{
			LogPatchFire("Health before", __originalMethod, __instance, __args);
		}

		private static void HealthPostfix(MethodBase __originalMethod, object __instance, object[] __args)
		{
			LogPatchFire("Health after", __originalMethod, __instance, __args);
		}

		private static void LogMovementPatchFire(string phase, MethodBase originalMethod, object instance, object[] args)
		{
			try
			{
				if (!ModLog.DebugEnabled || !DEBUG_DEEP_DUMP)
				{
					return;
				}

				string methodName = originalMethod == null ? "<unknown method>" : FormatMethod(originalMethod);
				ModLog.Debug(phase + ": " + methodName);
				ModLog.Debug(phase + " __instance type: " + (instance == null ? "<static/null>" : instance.GetType().FullName));

				LogMovementArguments(phase, originalMethod, args);

				if (ReflectionDump.TypeNameContainsArmy(instance == null ? null : instance.GetType()))
				{
					LogArmyMovementState(phase + " instance", instance);
				}

				foreach (object army in FindArmyObjects(args))
				{
					LogArmyMovementState(phase + " army", army);
				}
			}
			catch (Exception ex)
			{
				ModLog.Warn("Movement probe logging failed in " + phase + ": " + ex);
			}
		}

		private static void LogPatchFire(string phase, MethodBase originalMethod, object instance, object[] args)
		{
			try
			{
				if (!ModLog.DebugEnabled)
				{
					return;
				}

				string methodName = originalMethod == null ? "<unknown method>" : FormatMethod(originalMethod);
				ModLog.Debug(phase + ": " + methodName);
				ModLog.Debug(phase + " __instance type: " + (instance == null ? "<static/null>" : instance.GetType().FullName));

				if (instance != null)
				{
					ReflectionDump.DumpObjectFiltered(phase + " instance", instance);
					if (ReflectionDump.TypeNameContainsArmyOrUnit(instance.GetType()))
					{
						ReflectionDump.DumpObjectFilteredOnce(phase + " instance once", instance);
					}
				}

				LogArguments(phase, originalMethod, args);
			}
			catch (Exception ex)
			{
				ModLog.Warn("Probe logging failed in " + phase + ": " + ex);
			}
		}

		private static void LogMovementArguments(string phase, MethodBase originalMethod, object[] args)
		{
			ParameterInfo[] parameters = originalMethod == null ? new ParameterInfo[0] : originalMethod.GetParameters();
			int count = Math.Max(parameters.Length, args == null ? 0 : args.Length);

			if (count == 0)
			{
				ModLog.Debug(phase + " movement args: <none>");
				return;
			}

			for (int i = 0; i < count; i++)
			{
				ParameterInfo parameter = i < parameters.Length ? parameters[i] : null;
				object value = args != null && i < args.Length ? args[i] : null;
				string argName = parameter == null ? "__arg" + i : parameter.Name;

				if (IsMovementFocusedName(argName) || IsMovementFocusedName(parameter == null ? null : parameter.ParameterType.Name))
				{
					string declaredType = parameter == null ? "<unknown>" : FormatType(parameter.ParameterType);
					string runtimeType = value == null ? "<null>" : value.GetType().FullName;
					ModLog.Debug(phase + " movement arg[" + i + "] " + argName + " declared=" + declaredType + " runtime=" + runtimeType + " value=" + ReflectionDump.SafeToString(value));

					if (value != null && !ReflectionDump.TypeNameContainsArmy(value.GetType()))
					{
						ReflectionDump.DumpKnownMembers(phase + " movement arg " + argName, value, MovementMemberNames);
					}
				}
			}
		}

		private static void CaptureMovementSnapshot(MethodBase originalMethod, object instance, object[] args)
		{
			if (!ShouldCaptureMovementSnapshot(originalMethod))
			{
				return;
			}

			object army = FindFirstArmyObject(instance, args);
			if (army == null)
			{
				return;
			}

			MovementSnapshot snapshot = MovementSnapshot.Capture(army, originalMethod, args);
			UpdateArmyCache(snapshot);
			LogMutableMovementHintsOnce(army, snapshot);
			string key = GetMovementSnapshotKey(originalMethod, army, snapshot);

			lock (SnapshotLock)
			{
				MovementSnapshots[key] = snapshot;
			}
		}

		private static void LogMovementDiff(MethodBase originalMethod, object instance, object[] args)
		{
			if (!ShouldCaptureMovementSnapshot(originalMethod))
			{
				return;
			}

			object army = FindFirstArmyObject(instance, args);
			if (army == null)
			{
				return;
			}

			MovementSnapshot after = MovementSnapshot.Capture(army, originalMethod, args);
			UpdateArmyCache(after);
			LogMutableMovementHintsOnce(army, after);
			string key = GetMovementSnapshotKey(originalMethod, army, after);
			MovementSnapshot before = null;

			lock (SnapshotLock)
			{
				MovementSnapshots.TryGetValue(key, out before);
				MovementSnapshots.Remove(key);
			}

			if (before == null || !ShouldLogArmy(after))
			{
				return;
			}

			ModLog.Info(BuildArmyMoveLine(before, after));
		}

		private static bool ShouldCaptureMovementSnapshot(MethodBase originalMethod)
		{
			return originalMethod != null
				&& (originalMethod.Name == "MoveArmyTo"
					|| originalMethod.Name == "ExecuteMovement"
					|| originalMethod.Name == "ExecuteNextMoveInstruction");
		}

		private static object FindFirstArmyObject(object instance, object[] args)
		{
			if (ReflectionDump.TypeNameContainsArmy(instance == null ? null : instance.GetType()))
			{
				return instance;
			}

			object armyMember = FindArmyMember(instance);
			if (armyMember != null)
			{
				return armyMember;
			}

			foreach (object army in FindArmyObjects(args))
			{
				return army;
			}

			string entityGuid = ParseEntityGuid(ReflectionDump.SafeToString(instance));
			if (!string.IsNullOrEmpty(entityGuid))
			{
				ArmyCacheEntry cached = GetCachedArmy(entityGuid);
				if (cached != null && cached.ArmyObject != null)
				{
					return cached.ArmyObject;
				}
			}

			return null;
		}

		private static object FindArmyMember(object obj)
		{
			if (obj == null)
			{
				return null;
			}

			foreach (string name in new[] { "Entity", "Army", "army", "CurrentArmy", "currentArmy", "SimulationEntity", "UnitCollection", "Target", "Context", "Owner" })
			{
				object value = UnwrapReference(ReflectionDump.TryGetMemberValue(obj, name));
				if (ReflectionDump.TypeNameContainsArmy(value == null ? null : value.GetType()))
				{
					return value;
				}

				object nested = FindArmyMemberShallow(value);
				if (nested != null)
				{
					return nested;
				}
			}

			return null;
		}

		private static object FindArmyMemberShallow(object obj)
		{
			if (obj == null || ReflectionDump.TypeNameContainsArmy(obj.GetType()))
			{
				return obj;
			}

			foreach (string name in new[] { "Entity", "Army", "SimulationEntity", "UnitCollection", "Target" })
			{
				object value = UnwrapReference(ReflectionDump.TryGetMemberValue(obj, name));
				if (ReflectionDump.TypeNameContainsArmy(value == null ? null : value.GetType()))
				{
					return value;
				}
			}

			return null;
		}

		private static string GetMovementSnapshotKey(MethodBase originalMethod, object army, MovementSnapshot snapshot)
		{
			string methodName = originalMethod == null ? "<unknown>" : originalMethod.Name;
			if (snapshot != null && !string.IsNullOrEmpty(snapshot.ClientId))
			{
				return methodName + ":clientId:" + snapshot.ClientId;
			}

			return methodName + ":runtime:" + RuntimeHelpers.GetHashCode(army);
		}

		private static bool MatchesFocus(MovementSnapshot snapshot)
		{
			return string.IsNullOrEmpty(FocusClientId)
				|| string.Equals(snapshot.ClientId, FocusClientId, StringComparison.OrdinalIgnoreCase);
		}

		private static bool ShouldLogArmy(MovementSnapshot snapshot)
		{
			if (snapshot == null || !MatchesFocus(snapshot))
			{
				return false;
			}

			if (DebugLogAllArmies)
			{
				return true;
			}

			if (!LogOnlyHumanArmies)
			{
				return true;
			}

			if (string.Equals(snapshot.OwnerIsHuman, "True", StringComparison.OrdinalIgnoreCase)
				|| string.Equals(snapshot.OwnerIsHuman, "true", StringComparison.OrdinalIgnoreCase))
			{
				return true;
			}

			int empireIndex;
			return int.TryParse(snapshot.OwnerIndex, out empireIndex) && empireIndex == FocusEmpireIndex;
		}

		private static string BuildArmyMoveLine(MovementSnapshot before, MovementSnapshot after)
		{
			StringBuilder builder = new StringBuilder();
			builder.Append("[UnitProbe] ArmyMove");
			builder.Append(" armyClientId=");
			builder.Append(string.IsNullOrEmpty(after.ClientId) ? "?" : after.ClientId);
			builder.Append(" armyId=");
			builder.Append(string.IsNullOrEmpty(after.Id) ? "?" : after.Id);
			builder.Append(" empireIndex=");
			builder.Append(string.IsNullOrEmpty(after.OwnerIndex) ? "?" : after.OwnerIndex);
			builder.Append(" isHuman=");
			builder.AppendLine(string.IsNullOrEmpty(after.OwnerIsHuman) ? "?" : after.OwnerIsHuman);
			builder.Append("  tile=");
			builder.Append(string.IsNullOrEmpty(before.WorldPosition) ? "?" : before.WorldPosition);
			builder.Append("->");
			builder.Append(string.IsNullOrEmpty(after.WorldPosition) ? "?" : after.WorldPosition);
			builder.Append(" targetTile=");
			builder.Append(string.IsNullOrEmpty(after.NewArmyTileIndex) ? "?" : after.NewArmyTileIndex);
			builder.Append(" moveRemaining=");
			builder.Append(FormatValueWithRaw(after.MinRemainingMovementPoints, after.MinRemainingMovementPointsRaw));
			builder.Append("/");
			builder.Append(FormatValueWithRaw(after.MinMovementPoints, after.MinMovementPointsRaw));
			builder.Append(" ratio=");
			builder.Append(FormatValueWithRaw(after.MovementRatio, after.MovementRatioRaw));
			builder.Append(" health=");
			builder.Append(FormatValueWithRaw(after.HealthPoints, after.HealthPointsRaw));
			return builder.ToString();
		}

		private static void LogArguments(string phase, MethodBase originalMethod, object[] args)
		{
			ParameterInfo[] parameters = originalMethod == null ? new ParameterInfo[0] : originalMethod.GetParameters();
			int count = Math.Max(parameters.Length, args == null ? 0 : args.Length);

			if (count == 0)
			{
				ModLog.Debug(phase + " args: <none>");
				return;
			}

			for (int i = 0; i < count; i++)
			{
				ParameterInfo parameter = i < parameters.Length ? parameters[i] : null;
				object value = args != null && i < args.Length ? args[i] : null;
				string argName = parameter == null ? "__arg" + i : parameter.Name;
				string declaredType = parameter == null ? "<unknown>" : FormatType(parameter.ParameterType);
				string runtimeType = value == null ? "<null>" : value.GetType().FullName;

				ModLog.Debug(phase + " arg[" + i + "] " + argName + " declared=" + declaredType + " runtime=" + runtimeType + " value=" + ReflectionDump.SafeToString(value));

				Type typeToCheck = value == null ? parameter?.ParameterType : value.GetType();
				if (ReflectionDump.TypeNameContainsArmyOrUnit(typeToCheck))
				{
					ReflectionDump.DumpObjectFilteredOnce(phase + " arg " + argName, value);
				}
			}
		}

		private static IEnumerable<object> FindArmyObjects(object[] args)
		{
			if (args == null)
			{
				yield break;
			}

			HashSet<object> seen = new HashSet<object>();
			foreach (object arg in args)
			{
				if (arg == null || !ReflectionDump.TypeNameContainsArmy(arg.GetType()) || !seen.Add(arg))
				{
					continue;
				}

				yield return arg;
			}
		}

		private static void LogArmyMovementState(string label, object army)
		{
			if (army == null)
			{
				return;
			}

			ModLog.Debug(label + " type: " + army.GetType().FullName);
			ReflectionDump.DumpKnownMembers(label, army, MovementMemberNames);
			ReflectionDump.DumpObjectFilteredOnce(label + " deep once", army);
		}

		private static bool IsMovementFocusedName(string name)
		{
			if (string.IsNullOrEmpty(name))
			{
				return false;
			}

			return name.IndexOf("Army", StringComparison.OrdinalIgnoreCase) >= 0
				|| name.IndexOf("Id", StringComparison.OrdinalIgnoreCase) >= 0
				|| name.IndexOf("clientId", StringComparison.OrdinalIgnoreCase) >= 0
				|| name.IndexOf("Tile", StringComparison.OrdinalIgnoreCase) >= 0
				|| name.IndexOf("Destination", StringComparison.OrdinalIgnoreCase) >= 0
				|| name.IndexOf("newArmyTileIndex", StringComparison.OrdinalIgnoreCase) >= 0
				|| name.IndexOf("numberOfTiles", StringComparison.OrdinalIgnoreCase) >= 0
				|| name.IndexOf("AStarResults", StringComparison.OrdinalIgnoreCase) >= 0
				|| name.IndexOf("Path", StringComparison.OrdinalIgnoreCase) >= 0;
		}

		private static void UpdateArmyCache(MovementSnapshot snapshot)
		{
			if (snapshot == null || string.IsNullOrEmpty(snapshot.ClientId))
			{
				return;
			}

			lock (SnapshotLock)
			{
				ArmyCacheEntry entry;
				if (!ArmyCacheByClientId.TryGetValue(snapshot.ClientId, out entry))
				{
					entry = new ArmyCacheEntry();
					ArmyCacheByClientId[snapshot.ClientId] = entry;
				}

				entry.ArmyObject = snapshot.ArmyObject;
				entry.ArmyId = snapshot.Id;
				entry.EmpireIndex = snapshot.OwnerIndex;
				entry.IsHuman = snapshot.OwnerIsHuman;
				entry.CurrentWorldPosition = snapshot.WorldPosition;
				entry.MinRemainingMovementPoints = snapshot.MinRemainingMovementPoints;
				entry.MinMovementPoints = snapshot.MinMovementPoints;
				entry.MovementRatio = snapshot.MovementRatio;
				entry.HealthPoints = snapshot.HealthPoints;
				entry.HealthRatio = snapshot.HealthRatio;
			}
		}

		private static ArmyCacheEntry GetCachedArmy(string clientId)
		{
			if (string.IsNullOrEmpty(clientId))
			{
				return null;
			}

			lock (SnapshotLock)
			{
				ArmyCacheEntry entry;
				return ArmyCacheByClientId.TryGetValue(clientId, out entry) ? entry : null;
			}
		}

		private static string FormatValueWithRaw(string display, string raw)
		{
			string value = string.IsNullOrEmpty(display) ? "?" : display;
			return string.IsNullOrEmpty(raw) ? value : value + "(raw=" + raw + ")";
		}

		private static string ParseEntityGuid(string text)
		{
			if (string.IsNullOrEmpty(text))
			{
				return null;
			}

			Match match = Regex.Match(text, @"Entity\s+GUID\s*:\s*#?([0-9]+)", RegexOptions.IgnoreCase);
			return match.Success ? match.Groups[1].Value : null;
		}

		private static void LogMutableMovementHintsOnce(object army, MovementSnapshot snapshot)
		{
			if (army == null || snapshot == null || string.IsNullOrEmpty(snapshot.ClientId))
			{
				return;
			}

			foreach (string memberName in new[] { "MinRemainingMovementPoints", "MinMovementPoints", "MovementRatio", "HealthPoints" })
			{
				string key = snapshot.ClientId + ":" + memberName;
				lock (SnapshotLock)
				{
					if (!LoggedMutableMovementHints.Add(key))
					{
						continue;
					}
				}

				ReflectionDump.MemberReadResult result = ReflectionDump.TryGetMemberValueDetailed(army, memberName);
				if (result == null || result.Value == null)
				{
					continue;
				}

				ReflectionDump.SimulationPropertyRawInfo raw = ReflectionDump.TrySetOrReadSimulationPropertyRaw(result.Value);
				ModLog.Info("[UnitProbe] Candidate mutable movement property:"
					+ "\n  Army clientId=" + snapshot.ClientId
					+ " empireIndex=" + (string.IsNullOrEmpty(snapshot.OwnerIndex) ? "?" : snapshot.OwnerIndex)
					+ " member=" + result.DeclaringTypeName + "." + result.MemberName
					+ " type=" + result.MemberTypeName
					+ " raw=" + (string.IsNullOrEmpty(raw.FixedPointRawValue) ? "?" : raw.FixedPointRawValue)
					+ " writableField=" + raw.WritableField
					+ " writableProperty=" + raw.WritableProperty
					+ " isProperty=" + raw.IsProperty
					+ " isEditableProperty=" + raw.IsEditableProperty);
			}
		}

		private static OwnershipInfo ResolveOwnershipInfo(object army, string armyClientId, string armyId, string armyText)
		{
			if (army == null)
			{
				return OwnershipInfo.Empty;
			}

			string armyKey = !string.IsNullOrEmpty(armyClientId)
				? "clientId:" + armyClientId
				: "runtime:" + RuntimeHelpers.GetHashCode(army);

			lock (SnapshotLock)
			{
				OwnershipInfo cached;
				if (OwnershipByArmyKey.TryGetValue(armyKey, out cached))
				{
					return cached;
				}
			}

			OwnershipInfo info = FindOwnershipInfo(army);
			info.ArmyClientId = armyClientId;
			info.ArmyId = armyId;

			LogOwnershipInfoOnce(armyKey, army, armyText, info);

			lock (SnapshotLock)
			{
				OwnershipByArmyKey[armyKey] = info;
			}

			return info;
		}

		private static OwnershipInfo FindOwnershipInfo(object army)
		{
			OwnershipInfo best = OwnershipInfo.Empty;
			foreach (MemberValue member in EnumerateOwnershipMembers(army))
			{
				ApplyDirectOwnershipMember(best, member);

				object value = UnwrapReference(member.Value);
				if (value == null)
				{
					continue;
				}

				OwnershipInfo candidate = OwnershipInfo.FromOwnerObject(value, member.Name);
				if (candidate.HasAnyValue)
				{
					FillHumanFromEmpireIndex(candidate);
					return candidate;
				}

				if (!best.HasOwnerObject)
				{
					best = candidate;
				}
			}

			FillHumanFromEmpireIndex(best);
			return best;
		}

		private static void ApplyDirectOwnershipMember(OwnershipInfo info, MemberValue member)
		{
			if (info == null || member.Value == null || string.IsNullOrEmpty(member.Name))
			{
				return;
			}

			string value = ReflectionDump.ReadSimulationPropertyValue(member.Value);
			if (string.IsNullOrEmpty(value))
			{
				return;
			}

			if (member.Name.EndsWith(".EmpireIndex", StringComparison.OrdinalIgnoreCase) || member.Name.Equals("EmpireIndex", StringComparison.OrdinalIgnoreCase))
			{
				info.EmpireIndex = value;
			}
			else if (member.Name.EndsWith(".PlayerIndex", StringComparison.OrdinalIgnoreCase))
			{
				info.PlayerIndex = value;
			}
			else if (member.Name.EndsWith(".MajorEmpireIndex", StringComparison.OrdinalIgnoreCase))
			{
				info.MajorEmpireIndex = value;
			}
			else if (member.Name.EndsWith(".IsHuman", StringComparison.OrdinalIgnoreCase))
			{
				info.IsHuman = value;
			}
			else if (member.Name.EndsWith(".IsControlledByHuman", StringComparison.OrdinalIgnoreCase))
			{
				info.IsControlledByHuman = value;
			}
		}

		private static void FillHumanFromEmpireIndex(OwnershipInfo info)
		{
			if (info == null || !string.IsNullOrEmpty(info.IsHuman) || !string.IsNullOrEmpty(info.IsControlledByHuman))
			{
				return;
			}

			int empireIndex;
			if (int.TryParse(info.OwnerIndex, out empireIndex))
			{
				info.IsControlledByHuman = empireIndex == FocusEmpireIndex ? "True" : "False";
			}
		}

		private static void LogOwnershipInfoOnce(string armyKey, object army, string armyText, OwnershipInfo info)
		{
			StringBuilder builder = new StringBuilder();
			builder.Append("[UnitProbe] Army ownership ");
			builder.Append(armyKey);
			builder.Append(" army=");
			builder.AppendLine(string.IsNullOrEmpty(armyText) ? ReflectionDump.SafeToString(army) : armyText);

			bool wroteMember = false;
			foreach (MemberValue member in EnumerateOwnershipMembers(army))
			{
				object unwrapped = UnwrapReference(member.Value);
				builder.Append("  ");
				builder.Append(member.Name);
				builder.Append(" [");
				builder.Append(member.TypeName);
				builder.Append("] = ");
				builder.AppendLine(ReflectionDump.SafeToString(unwrapped ?? member.Value));
				wroteMember = true;
			}

			builder.Append("  owner=");
			builder.AppendLine(string.IsNullOrEmpty(info.OwnerText) ? "?" : info.OwnerText);
			builder.Append("  Id=");
			builder.AppendLine(string.IsNullOrEmpty(info.EmpireId) ? "?" : info.EmpireId);
			builder.Append("  clientId=");
			builder.AppendLine(string.IsNullOrEmpty(info.ClientId) ? "?" : info.ClientId);
			builder.Append("  EmpireIndex=");
			builder.AppendLine(string.IsNullOrEmpty(info.EmpireIndex) ? "?" : info.EmpireIndex);
			builder.Append("  Index=");
			builder.AppendLine(string.IsNullOrEmpty(info.Index) ? "?" : info.Index);
			builder.Append("  PlayerIndex=");
			builder.AppendLine(string.IsNullOrEmpty(info.PlayerIndex) ? "?" : info.PlayerIndex);
			builder.Append("  MajorEmpireIndex=");
			builder.AppendLine(string.IsNullOrEmpty(info.MajorEmpireIndex) ? "?" : info.MajorEmpireIndex);
			builder.Append("  ownerIndex=");
			builder.AppendLine(string.IsNullOrEmpty(info.OwnerIndex) ? "?" : info.OwnerIndex);
			builder.Append("  FactionName=");
			builder.AppendLine(string.IsNullOrEmpty(info.FactionName) ? "?" : info.FactionName);
			builder.Append("  Name=");
			builder.AppendLine(string.IsNullOrEmpty(info.Name) ? "?" : info.Name);
			builder.Append("  IsHuman=");
			builder.AppendLine(string.IsNullOrEmpty(info.IsHuman) ? "?" : info.IsHuman);
			builder.Append("  IsControlledByHuman=");
			builder.Append(string.IsNullOrEmpty(info.IsControlledByHuman) ? "?" : info.IsControlledByHuman);

			if ((wroteMember || info.HasOwnerObject) && ShouldLogOwnershipDiscovery(info))
			{
				ModLog.Info(builder.ToString());
			}
		}

		private static bool ShouldLogOwnershipDiscovery(OwnershipInfo info)
		{
			if (DebugLogAllArmies || ModLog.DebugEnabled)
			{
				return true;
			}

			if (info == null)
			{
				return false;
			}

			if (string.Equals(info.IsHuman, "True", StringComparison.OrdinalIgnoreCase)
				|| string.Equals(info.IsControlledByHuman, "True", StringComparison.OrdinalIgnoreCase))
			{
				return true;
			}

			int empireIndex;
			return int.TryParse(info.OwnerIndex, out empireIndex) && empireIndex == FocusEmpireIndex;
		}

		private static IEnumerable<MemberValue> EnumerateOwnershipMembers(object obj)
		{
			if (obj == null)
			{
				yield break;
			}

			Type type = obj.GetType();
			for (Type current = type; current != null; current = current.BaseType)
			{
				FieldInfo[] fields;
				try
				{
					fields = current.GetFields(BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.DeclaredOnly);
				}
				catch
				{
					fields = new FieldInfo[0];
				}

				foreach (FieldInfo field in fields)
				{
					if (!IsOwnershipMember(field.Name, field.FieldType))
					{
						continue;
					}

					object value = null;
					try
					{
						value = field.GetValue(obj);
					}
					catch
					{
					}

					yield return new MemberValue(field.DeclaringType.FullName + "." + field.Name, FormatType(field.FieldType), value);
				}

				PropertyInfo[] properties;
				try
				{
					properties = current.GetProperties(BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.DeclaredOnly);
				}
				catch
				{
					properties = new PropertyInfo[0];
				}

				foreach (PropertyInfo property in properties)
				{
					if (!IsOwnershipMember(property.Name, property.PropertyType) || property.GetIndexParameters().Length != 0)
					{
						continue;
					}

					object value = null;
					try
					{
						MethodInfo getter = property.GetGetMethod(true);
						value = getter == null ? null : getter.Invoke(obj, null);
					}
					catch
					{
					}

					yield return new MemberValue(property.DeclaringType.FullName + "." + property.Name, FormatType(property.PropertyType), value);
				}
			}
		}

		private static bool IsOwnershipMember(string name, Type type)
		{
			string typeName = type == null ? string.Empty : type.FullName ?? type.Name;
			foreach (string part in OwnershipNameParts)
			{
				if ((!string.IsNullOrEmpty(name) && name.IndexOf(part, StringComparison.OrdinalIgnoreCase) >= 0)
					|| typeName.IndexOf(part, StringComparison.OrdinalIgnoreCase) >= 0)
				{
					return true;
				}
			}

			return false;
		}

		private static object UnwrapReference(object value)
		{
			if (value == null)
			{
				return null;
			}

			object current = value;
			HashSet<object> seen = new HashSet<object>();
			for (int i = 0; i < 4; i++)
			{
				if (current == null || !seen.Add(current) || !IsReferenceLike(current.GetType()))
				{
					return current;
				}

				object next = TryGetNamedMemberOrMethod(current, "Entity")
					?? TryGetNamedMemberOrMethod(current, "Value")
					?? TryGetNamedMemberOrMethod(current, "Target")
					?? TryGetNamedMemberOrMethod(current, "Object")
					?? TryGetNamedMemberOrMethod(current, "Item")
					?? TryGetNamedMemberOrMethod(current, "Get")
					?? TryGetNamedMemberOrMethod(current, "Resolve");

				if (next == null || ReferenceEquals(next, current))
				{
					return current;
				}

				current = next;
			}

			return current;
		}

		private static bool IsReferenceLike(Type type)
		{
			if (type == null)
			{
				return false;
			}

			string name = type.FullName ?? type.Name;
			return name.IndexOf("Amplitude.Framework.Simulation.Reference", StringComparison.OrdinalIgnoreCase) >= 0
				|| name.IndexOf("Reference`", StringComparison.OrdinalIgnoreCase) >= 0;
		}

		private static object TryGetNamedMemberOrMethod(object obj, string name)
		{
			object value = ReflectionDump.TryGetMemberValue(obj, name);
			if (value != null)
			{
				return value;
			}

			try
			{
				MethodInfo method = obj.GetType().GetMethod(name, BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic, null, Type.EmptyTypes, null);
				return method == null ? null : method.Invoke(obj, null);
			}
			catch
			{
				return null;
			}
		}

		private static string ReadOwnerValue(object owner, params string[] names)
		{
			if (owner == null || names == null)
			{
				return null;
			}

			foreach (string name in names)
			{
				object value = ReflectionDump.TryGetMemberValue(owner, name);
				if (value != null)
				{
					return ReflectionDump.ReadSimulationPropertyValue(value);
				}
			}

			return null;
		}

		private sealed class ArmyCacheEntry
		{
			public object ArmyObject;
			public string ArmyId;
			public string EmpireIndex;
			public string IsHuman;
			public string CurrentWorldPosition;
			public string MinRemainingMovementPoints;
			public string MinMovementPoints;
			public string MovementRatio;
			public string HealthPoints;
			public string HealthRatio;
		}

		private static string ParseNamedValue(string text, params string[] names)
		{
			if (string.IsNullOrEmpty(text) || names == null)
			{
				return null;
			}

			foreach (string name in names)
			{
				Match match = Regex.Match(text, @"(?:^|[\s,;({\[])" + Regex.Escape(name) + @"\s*[:=]\s*([^\s,;)}\]]+)", RegexOptions.IgnoreCase);
				if (match.Success)
				{
					return match.Groups[1].Value;
				}
			}

			return null;
		}

		private struct MemberValue
		{
			public readonly string Name;
			public readonly string TypeName;
			public readonly object Value;

			public MemberValue(string name, string typeName, object value)
			{
				Name = name;
				TypeName = typeName;
				Value = value;
			}
		}

		private sealed class OwnershipInfo
		{
			public static OwnershipInfo Empty
			{
				get { return new OwnershipInfo(); }
			}

			public string ArmyClientId;
			public string ArmyId;
			public string SourceMember;
			public string OwnerText;
			public string EmpireId;
			public string ClientId;
			public string EmpireIndex;
			public string Index;
			public string PlayerIndex;
			public string MajorEmpireIndex;
			public string FactionName;
			public string Name;
			public string IsHuman;
			public string IsControlledByHuman;

			public bool HasOwnerObject
			{
				get { return !string.IsNullOrEmpty(OwnerText); }
			}

			public bool HasAnyValue
			{
				get
				{
					return !string.IsNullOrEmpty(EmpireId)
						|| !string.IsNullOrEmpty(ClientId)
						|| !string.IsNullOrEmpty(OwnerIndex)
						|| !string.IsNullOrEmpty(IsHuman)
						|| !string.IsNullOrEmpty(IsControlledByHuman)
						|| !string.IsNullOrEmpty(FactionName)
						|| !string.IsNullOrEmpty(Name);
				}
			}

			public string OwnerIndex
			{
				get
				{
					return FirstNonEmpty(EmpireIndex, Index, PlayerIndex, MajorEmpireIndex);
				}
			}

			public static OwnershipInfo FromOwnerObject(object owner, string sourceMember)
			{
				if (owner == null)
				{
					return Empty;
				}

				string text = ReflectionDump.SafeToString(owner);
				return new OwnershipInfo
				{
					SourceMember = sourceMember,
					OwnerText = text,
					EmpireId = ReadOwnerValue(owner, "Id", "EmpireId") ?? ParseNamedValue(text, "Id", "EmpireId"),
					ClientId = ReadOwnerValue(owner, "clientId", "ClientId") ?? ParseNamedValue(text, "clientId", "ClientId"),
					EmpireIndex = ReadOwnerValue(owner, "EmpireIndex") ?? ParseNamedValue(text, "EmpireIndex"),
					Index = ReadOwnerValue(owner, "Index") ?? ParseNamedValue(text, "Index"),
					PlayerIndex = ReadOwnerValue(owner, "PlayerIndex") ?? ParseNamedValue(text, "PlayerIndex"),
					MajorEmpireIndex = ReadOwnerValue(owner, "MajorEmpireIndex") ?? ParseNamedValue(text, "MajorEmpireIndex"),
					FactionName = ReadOwnerValue(owner, "FactionName") ?? ParseNamedValue(text, "FactionName"),
					Name = ReadOwnerValue(owner, "Name") ?? ParseNamedValue(text, "Name"),
					IsHuman = ReadOwnerValue(owner, "IsHuman") ?? ParseNamedValue(text, "IsHuman"),
					IsControlledByHuman = ReadOwnerValue(owner, "IsControlledByHuman") ?? ParseNamedValue(text, "IsControlledByHuman")
				};
			}

			private static string FirstNonEmpty(params string[] values)
			{
				foreach (string value in values)
				{
					if (!string.IsNullOrEmpty(value))
					{
						return value;
					}
				}

				return null;
			}
		}

		private sealed class MovementSnapshot
		{
			public object ArmyObject;
			public string ArmyText;
			public string ClientId;
			public string Id;
			public string WorldPosition;
			public string NewArmyTileIndex;
			public string NumberOfTiles;
			public string MovementRatio;
			public string MinRemainingMovementPoints;
			public string MinMovementPoints;
			public string LandSpeed;
			public string GodSpeed;
			public string HealthPoints;
			public string HealthRatio;
			public string MinRemainingMovementPointsRaw;
			public string MinMovementPointsRaw;
			public string MovementRatioRaw;
			public string HealthPointsRaw;
			public string OwnerEmpireId;
			public string OwnerClientId;
			public string OwnerIndex;
			public string OwnerIsHuman;

			public static MovementSnapshot Capture(object army, MethodBase originalMethod, object[] args)
			{
				string armyText = ReflectionDump.SafeToString(army);
				string clientId = ReadArmyValue(army, "clientId", "ClientId") ?? ParseNamedValue(armyText, "clientId", "ClientId") ?? ParseEntityGuid(armyText);
				string id = ReadArmyValue(army, "Id", "ArmyId") ?? ParseNamedValue(armyText, "Id", "ArmyId");
				OwnershipInfo ownership = ResolveOwnershipInfo(army, clientId, id, armyText);
				return new MovementSnapshot
				{
					ArmyObject = army,
					ArmyText = armyText,
					ClientId = clientId,
					Id = id,
					WorldPosition = ReadArmyValue(army, "WorldPosition"),
					NewArmyTileIndex = ReadArgumentValue(originalMethod, args, "newArmyTileIndex", "NewArmyTileIndex") ?? ReadArmyValue(army, "newArmyTileIndex", "NewArmyTileIndex"),
					NumberOfTiles = ReadArgumentValue(originalMethod, args, "numberOfTiles", "NumberOfTiles") ?? ReadArmyValue(army, "numberOfTiles", "NumberOfTiles"),
					MovementRatio = ReadArmyValue(army, "MovementRatio"),
					MinRemainingMovementPoints = ReadArmyValue(army, "MinRemainingMovementPoints"),
					MinMovementPoints = ReadArmyValue(army, "MinMovementPoints"),
					LandSpeed = ReadArmyValue(army, "LandSpeed"),
					GodSpeed = ReadArmyValue(army, "GodSpeed"),
					HealthPoints = ReadArmyValue(army, "HealthPoints"),
					HealthRatio = ReadArmyValue(army, "HealthRatio"),
					MinRemainingMovementPointsRaw = ReadArmyRawValue(army, "MinRemainingMovementPoints"),
					MinMovementPointsRaw = ReadArmyRawValue(army, "MinMovementPoints"),
					MovementRatioRaw = ReadArmyRawValue(army, "MovementRatio"),
					HealthPointsRaw = ReadArmyRawValue(army, "HealthPoints"),
					OwnerEmpireId = ownership.EmpireId,
					OwnerClientId = ownership.ClientId,
					OwnerIndex = ownership.OwnerIndex,
					OwnerIsHuman = string.IsNullOrEmpty(ownership.IsHuman) ? ownership.IsControlledByHuman : ownership.IsHuman
				};
			}

			private static string ReadArmyValue(object army, params string[] names)
			{
				if (army == null || names == null)
				{
					return null;
				}

				foreach (string name in names)
				{
					object value = ReflectionDump.TryGetMemberValue(army, name);
					if (value != null)
					{
						return ReflectionDump.ReadSimulationPropertyValue(value);
					}
				}

				return null;
			}

			private static string ReadArmyRawValue(object army, string name)
			{
				ReflectionDump.MemberReadResult result = ReflectionDump.TryGetMemberValueDetailed(army, name);
				if (result == null || result.Value == null)
				{
					return null;
				}

				return ReflectionDump.TrySetOrReadSimulationPropertyRaw(result.Value).FixedPointRawValue;
			}

			private static string ReadArgumentValue(MethodBase originalMethod, object[] args, params string[] names)
			{
				if (originalMethod == null || args == null || names == null)
				{
					return null;
				}

				ParameterInfo[] parameters = originalMethod.GetParameters();
				int count = Math.Min(parameters.Length, args.Length);
				for (int i = 0; i < count; i++)
				{
					foreach (string name in names)
					{
						if (parameters[i].Name != null && parameters[i].Name.Equals(name, StringComparison.OrdinalIgnoreCase))
						{
							return ReflectionDump.ReadSimulationPropertyValue(args[i]);
						}
					}
				}

				return null;
			}
		}

		private static bool IsHealthCandidate(MethodInfo method)
		{
			string declaringTypeName = method.DeclaringType == null ? string.Empty : method.DeclaringType.FullName ?? method.DeclaringType.Name;
			string combined = declaringTypeName + "." + method.Name;
			return HealthCandidateParts.Any(part => combined.IndexOf(part, StringComparison.OrdinalIgnoreCase) >= 0);
		}

		private static bool IsStrongHealthPatchTarget(MethodInfo method)
		{
			return StrongHealthMethodParts.Any(part => method.Name.IndexOf(part, StringComparison.OrdinalIgnoreCase) >= 0);
		}

		private static bool IsExperimentalHealthPatchTarget(MethodInfo method)
		{
			if (method == null || method.DeclaringType == null)
			{
				return false;
			}

			string namespaceName = method.DeclaringType.Namespace ?? string.Empty;
			return namespaceName.StartsWith("Amplitude.Mercury.Simulation", StringComparison.Ordinal);
		}

		private static IEnumerable<MethodInfo> GetPatchableMethods(Type type)
		{
			if (type == null || IsBlockedNamespace(type.Namespace))
			{
				yield break;
			}

			MethodInfo[] methods;
			try
			{
				methods = type.GetMethods(BindingFlags.Instance | BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.DeclaredOnly);
			}
			catch
			{
				yield break;
			}

			foreach (MethodInfo method in methods)
			{
				if (method == null)
				{
					continue;
				}

				if (!IsSafePatchTarget(method))
				{
					continue;
				}

				MethodBody body;
				try
				{
					body = method.GetMethodBody();
				}
				catch
				{
					continue;
				}

				if (method.IsAbstract
					|| method.IsConstructor
					|| method.ContainsGenericParameters
					|| method.IsGenericMethodDefinition
					|| body == null)
				{
					continue;
				}

				yield return method;
			}
		}

		private static bool IsSafePatchTarget(MethodInfo method)
		{
			if (method == null
				|| method.DeclaringType == null
				|| method.IsConstructor
				|| method.IsSpecialName
				|| method.Name.StartsWith("get_", StringComparison.Ordinal)
				|| method.Name.StartsWith("set_", StringComparison.Ordinal))
			{
				return false;
			}

			return !IsBlockedNamespace(method.DeclaringType.Namespace);
		}

		private static bool IsBlockedNamespace(string namespaceName)
		{
			if (string.IsNullOrEmpty(namespaceName))
			{
				return false;
			}

			foreach (string prefix in BlockedNamespacePrefixes)
			{
				string root = prefix.EndsWith(".", StringComparison.Ordinal) ? prefix.Substring(0, prefix.Length - 1) : prefix;
				if (namespaceName.Equals(root, StringComparison.Ordinal)
					|| namespaceName.StartsWith(prefix, StringComparison.Ordinal))
				{
					return true;
				}
			}

			return false;
		}

		private static bool ShouldScanAssembly(Assembly assembly)
		{
			if (assembly == null || assembly.IsDynamic)
			{
				return false;
			}

			AssemblyName assemblyName;
			try
			{
				assemblyName = assembly.GetName();
			}
			catch
			{
				return false;
			}

			string name = assemblyName == null ? null : assemblyName.Name;
			if (string.IsNullOrEmpty(name))
			{
				return false;
			}

			if (name.StartsWith("Amplitude.Mercury", StringComparison.Ordinal))
			{
				return true;
			}

			return false;
		}

		private static IEnumerable<Type> SafeGetTypes(Assembly assembly)
		{
			try
			{
				return assembly.GetTypes();
			}
			catch (ReflectionTypeLoadException ex)
			{
				return ex.Types.Where(type => type != null);
			}
			catch
			{
				return new Type[0];
			}
		}

		private static string FormatMethod(MethodBase method)
		{
			if (method == null)
			{
				return "<null method>";
			}

			string typeName = method.DeclaringType == null ? "<no declaring type>" : method.DeclaringType.FullName;
			ParameterInfo[] parameters = method.GetParameters();
			return typeName + "." + method.Name + "(" + string.Join(", ", parameters.Select(parameter => FormatType(parameter.ParameterType) + " " + parameter.Name).ToArray()) + ")";
		}

		private static string FormatType(Type type)
		{
			if (type == null)
			{
				return "<null type>";
			}

			return type.FullName ?? type.Name;
		}
	}
}
