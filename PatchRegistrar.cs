using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using HarmonyLib;

namespace EL2UnitProbe
{
	public static class PatchRegistrar
	{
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

		public static void Register(Harmony harmony)
		{
			if (harmony == null)
			{
				ModLog.Error("Cannot register patches: Harmony instance is null");
				return;
			}

			PatchMovementMethods(harmony);
			ScanAndPatchHealthMethods(harmony);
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

						if (!IsStrongHealthPatchTarget(method))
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
			LogPatchFire("Movement prefix", __originalMethod, __instance, __args);
		}

		private static void MovementPostfix(MethodBase __originalMethod, object __instance, object[] __args)
		{
			LogPatchFire("Movement postfix", __originalMethod, __instance, __args);
		}

		private static void HealthPrefix(MethodBase __originalMethod, object __instance, object[] __args)
		{
			LogPatchFire("Health before", __originalMethod, __instance, __args);
		}

		private static void HealthPostfix(MethodBase __originalMethod, object __instance, object[] __args)
		{
			LogPatchFire("Health after", __originalMethod, __instance, __args);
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

		private static IEnumerable<MethodInfo> GetPatchableMethods(Type type)
		{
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
				if (method == null
					|| method.IsAbstract
					|| method.ContainsGenericParameters
					|| method.IsGenericMethodDefinition
					|| method.GetMethodBody() == null)
				{
					continue;
				}

				yield return method;
			}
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
