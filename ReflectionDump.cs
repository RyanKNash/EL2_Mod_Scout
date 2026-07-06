using System;
using System.Collections.Generic;
using System.Reflection;
using System.Text;

namespace EL2UnitProbe
{
	public static class ReflectionDump
	{
		private const bool DEBUG_DEEP_DUMP = false;
		private static readonly HashSet<Type> DumpedTypes = new HashSet<Type>();
		private static readonly string[] InterestingNameParts =
		{
			"Movement",
			"Move",
			"Speed",
			"Action",
			"Point",
			"Current",
			"Max",
			"Tile",
			"Position",
			"Health",
			"Hit",
			"Life"
		};

		public static void DumpObjectFilteredOnce(string label, object obj)
		{
			if (obj == null)
			{
				ModLog.Debug(label + ": <null>");
				return;
			}

			Type type = obj.GetType();
			lock (DumpedTypes)
			{
				if (DumpedTypes.Contains(type))
				{
					return;
				}

				DumpedTypes.Add(type);
			}

			DumpObjectFiltered(label, obj);
		}

		public static void DumpObjectFiltered(string label, object obj)
		{
			if (obj == null)
			{
				ModLog.Debug(label + ": <null>");
				return;
			}

			try
			{
				Type type = obj.GetType();
				ModLog.Debug(label + ": " + type.FullName + " = " + SafeToString(obj));

				foreach (FieldInfo field in GetAllFields(type))
				{
					if (!IsInterestingName(field.Name))
					{
						continue;
					}

					object value;
					try
					{
						value = field.GetValue(obj);
					}
					catch (Exception ex)
					{
						value = "<field getter threw " + ex.GetType().Name + ": " + ex.Message + ">";
					}

					ModLog.Debug(label + "." + field.DeclaringType.FullName + "." + field.Name + " [" + FormatType(field.FieldType) + "] = " + SafeToString(value));
				}

				foreach (PropertyInfo property in GetAllProperties(type))
				{
					if (!IsInterestingName(property.Name) || property.GetIndexParameters().Length != 0)
					{
						continue;
					}

					object value;
					try
					{
						MethodInfo getter = property.GetGetMethod(true);
						value = getter == null ? "<no getter>" : getter.Invoke(obj, null);
					}
					catch (Exception ex)
					{
						Exception real = ex is TargetInvocationException && ex.InnerException != null ? ex.InnerException : ex;
						value = "<property getter threw " + real.GetType().Name + ": " + real.Message + ">";
					}

					ModLog.Debug(label + "." + property.DeclaringType.FullName + "." + property.Name + " [" + FormatType(property.PropertyType) + "] = " + SafeToString(value));
				}
			}
			catch (Exception ex)
			{
				ModLog.Warn("Failed filtered dump for " + label + ": " + ex);
			}
		}

		public static void DumpKnownMembers(string label, object obj, IEnumerable<string> memberNames)
		{
			if (obj == null || memberNames == null)
			{
				return;
			}

			foreach (string memberName in memberNames)
			{
				if (string.IsNullOrEmpty(memberName))
				{
					continue;
				}

				object value = TryGetMemberValue(obj, memberName);
				if (value != null)
				{
					ModLog.Debug(label + "." + memberName + " = " + ReadSimulationPropertyValue(value));
				}
			}
		}

		public static object TryGetMemberValue(object obj, string name)
		{
			if (obj == null || string.IsNullOrEmpty(name))
			{
				return null;
			}

			Type type = obj.GetType();
			foreach (FieldInfo field in GetAllFields(type))
			{
				if (!MemberNameMatches(field.Name, name))
				{
					continue;
				}

				try
				{
					return field.GetValue(obj);
				}
				catch
				{
					return null;
				}
			}

			foreach (PropertyInfo property in GetAllProperties(type))
			{
				if (!MemberNameMatches(property.Name, name) || property.GetIndexParameters().Length != 0)
				{
					continue;
				}

				try
				{
					MethodInfo getter = property.GetGetMethod(true);
					return getter == null ? null : getter.Invoke(obj, null);
				}
				catch
				{
					return null;
				}
			}

			return null;
		}

		public static string ReadSimulationPropertyValue(object propertyObj)
		{
			if (propertyObj == null)
			{
				return null;
			}

			if (DEBUG_DEEP_DUMP && ModLog.DebugEnabled && IsSimulationPropertyType(propertyObj.GetType()))
			{
				DumpObjectFilteredOnce("Simulation property internals", propertyObj);
			}

			string[] memberNames =
			{
				"Value",
				"CurrentValue",
				"BaseValue",
				"FinalValue"
			};

			foreach (string memberName in memberNames)
			{
				object value = TryGetMemberValue(propertyObj, memberName);
				if (value != null)
				{
					return SafeToString(value);
				}
			}

			string[] methodNames =
			{
				"GetValue",
				"ToFixedPoint"
			};

			foreach (string methodName in methodNames)
			{
				object value = TryInvokeParameterlessMethod(propertyObj, methodName);
				if (value != null)
				{
					return SafeToString(value);
				}
			}

			return SafeToString(propertyObj);
		}

		public static MemberReadResult TryGetMemberValueDetailed(object obj, string name)
		{
			if (obj == null || string.IsNullOrEmpty(name))
			{
				return null;
			}

			Type type = obj.GetType();
			foreach (FieldInfo field in GetAllFields(type))
			{
				if (!MemberNameMatches(field.Name, name))
				{
					continue;
				}

				try
				{
					return new MemberReadResult
					{
						MemberName = field.Name,
						DeclaringTypeName = field.DeclaringType == null ? "<unknown>" : field.DeclaringType.FullName,
						MemberTypeName = FormatType(field.FieldType),
						Value = field.GetValue(obj),
						WritableField = !field.IsInitOnly && !field.IsLiteral,
						WritableProperty = false
					};
				}
				catch
				{
					return null;
				}
			}

			foreach (PropertyInfo property in GetAllProperties(type))
			{
				if (!MemberNameMatches(property.Name, name) || property.GetIndexParameters().Length != 0)
				{
					continue;
				}

				try
				{
					MethodInfo getter = property.GetGetMethod(true);
					MethodInfo setter = property.GetSetMethod(true);
					return new MemberReadResult
					{
						MemberName = property.Name,
						DeclaringTypeName = property.DeclaringType == null ? "<unknown>" : property.DeclaringType.FullName,
						MemberTypeName = FormatType(property.PropertyType),
						Value = getter == null ? null : getter.Invoke(obj, null),
						WritableField = false,
						WritableProperty = setter != null
					};
				}
				catch
				{
					return null;
				}
			}

			return null;
		}

		public static SimulationPropertyRawInfo TrySetOrReadSimulationPropertyRaw(object propertyObj)
		{
			SimulationPropertyRawInfo info = new SimulationPropertyRawInfo();
			if (propertyObj == null)
			{
				return info;
			}

			Type type = propertyObj.GetType();
			string typeName = type.FullName ?? type.Name;
			info.TypeName = typeName;
			info.IsProperty = typeName.IndexOf("Amplitude.Framework.Simulation.Property", StringComparison.OrdinalIgnoreCase) >= 0
				|| typeName.EndsWith(".Property", StringComparison.OrdinalIgnoreCase)
				|| typeName.IndexOf("Property`", StringComparison.OrdinalIgnoreCase) >= 0;
			info.IsEditableProperty = typeName.IndexOf("EditableProperty", StringComparison.OrdinalIgnoreCase) >= 0;

			MemberReadResult raw = TryGetMemberValueDetailed(propertyObj, "FixedPointRawValue");
			if (raw != null)
			{
				info.FixedPointRawValue = SafeToString(raw.Value);
				info.WritableField = raw.WritableField;
				info.WritableProperty = raw.WritableProperty;
			}

			return info;
		}

		public sealed class MemberReadResult
		{
			public string MemberName;
			public string DeclaringTypeName;
			public string MemberTypeName;
			public object Value;
			public bool WritableField;
			public bool WritableProperty;
		}

		public sealed class SimulationPropertyRawInfo
		{
			public string TypeName;
			public string FixedPointRawValue;
			public bool WritableField;
			public bool WritableProperty;
			public bool IsProperty;
			public bool IsEditableProperty;
		}

		public static string SafeToString(object obj)
		{
			if (obj == null)
			{
				return "<null>";
			}

			try
			{
				string text = obj.ToString();
				if (text == null)
				{
					return "<ToString returned null>";
				}

				text = text.Replace("\r", "\\r").Replace("\n", "\\n");
				return text.Length <= 500 ? text : text.Substring(0, 500) + "...";
			}
			catch (Exception ex)
			{
				return "<ToString threw " + ex.GetType().Name + ": " + ex.Message + ">";
			}
		}

		public static bool TypeNameContainsArmyOrUnit(Type type)
		{
			if (type == null)
			{
				return false;
			}

			string name = type.FullName ?? type.Name;
			return name.IndexOf("Army", StringComparison.OrdinalIgnoreCase) >= 0
				|| name.IndexOf("Unit", StringComparison.OrdinalIgnoreCase) >= 0;
		}

		public static bool TypeNameContainsArmy(Type type)
		{
			if (type == null)
			{
				return false;
			}

			string name = type.FullName ?? type.Name;
			return name.IndexOf("Army", StringComparison.OrdinalIgnoreCase) >= 0;
		}

		private static object TryInvokeParameterlessMethod(object obj, string methodName)
		{
			if (obj == null || string.IsNullOrEmpty(methodName))
			{
				return null;
			}

			try
			{
				MethodInfo method = obj.GetType().GetMethod(methodName, BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic, null, Type.EmptyTypes, null);
				return method == null ? null : method.Invoke(obj, null);
			}
			catch
			{
				return null;
			}
		}

		private static bool IsSimulationPropertyType(Type type)
		{
			if (type == null)
			{
				return false;
			}

			string name = type.FullName ?? type.Name;
			return name.IndexOf("Amplitude.Framework.Simulation.Property", StringComparison.OrdinalIgnoreCase) >= 0
				|| name.IndexOf("EditableProperty", StringComparison.OrdinalIgnoreCase) >= 0;
		}

		private static bool MemberNameMatches(string actualName, string requestedName)
		{
			if (string.IsNullOrEmpty(actualName) || string.IsNullOrEmpty(requestedName))
			{
				return false;
			}

			return actualName.Equals(requestedName, StringComparison.OrdinalIgnoreCase)
				|| actualName.EndsWith("." + requestedName, StringComparison.OrdinalIgnoreCase);
		}

		private static IEnumerable<FieldInfo> GetAllFields(Type type)
		{
			for (Type current = type; current != null; current = current.BaseType)
			{
				foreach (FieldInfo field in current.GetFields(BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.DeclaredOnly))
				{
					yield return field;
				}
			}
		}

		private static IEnumerable<PropertyInfo> GetAllProperties(Type type)
		{
			for (Type current = type; current != null; current = current.BaseType)
			{
				foreach (PropertyInfo property in current.GetProperties(BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.DeclaredOnly))
				{
					yield return property;
				}
			}
		}

		private static bool IsInterestingName(string name)
		{
			if (string.IsNullOrEmpty(name))
			{
				return false;
			}

			foreach (string part in InterestingNameParts)
			{
				if (name.IndexOf(part, StringComparison.OrdinalIgnoreCase) >= 0)
				{
					return true;
				}
			}

			return false;
		}

		private static string FormatType(Type type)
		{
			if (type == null)
			{
				return "<null type>";
			}

			if (!type.IsGenericType)
			{
				return type.FullName ?? type.Name;
			}

			StringBuilder builder = new StringBuilder();
			string name = type.FullName ?? type.Name;
			int tick = name.IndexOf('`');
			builder.Append(tick >= 0 ? name.Substring(0, tick) : name);
			builder.Append("<");
			Type[] args = type.GetGenericArguments();
			for (int i = 0; i < args.Length; i++)
			{
				if (i > 0)
				{
					builder.Append(", ");
				}

				builder.Append(FormatType(args[i]));
			}

			builder.Append(">");
			return builder.ToString();
		}
	}
}
