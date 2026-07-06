using System;
using System.Collections.Generic;
using System.Reflection;
using System.Text;

namespace EL2UnitProbe
{
	public static class ReflectionDump
	{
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
					ModLog.Debug(label + "." + memberName + " = " + SafeToString(value));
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
				if (!field.Name.Equals(name, StringComparison.OrdinalIgnoreCase))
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
				if (!property.Name.Equals(name, StringComparison.OrdinalIgnoreCase) || property.GetIndexParameters().Length != 0)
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
