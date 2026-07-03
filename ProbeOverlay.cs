using UnityEngine;

namespace EL2UnitProbe
{
	public static class ProbeOverlay
	{
		private static readonly Rect BoxRect = new Rect(8f, 8f, 176f, 58f);
		private static GUIStyle boxStyle;
		private static GUIStyle labelStyle;

		public static void Draw()
		{
			EnsureStyles();

			GUI.Box(BoxRect, GUIContent.none, boxStyle);
			GUI.Label(
				new Rect(BoxRect.x + 8f, BoxRect.y + 7f, BoxRect.width - 16f, BoxRect.height - 14f),
				"EL2 Unit Probe Running\nLogger-only mod\nRemove DLL when done",
				labelStyle);
		}

		private static void EnsureStyles()
		{
			if (boxStyle != null && labelStyle != null)
			{
				return;
			}

			boxStyle = new GUIStyle(GUI.skin.box)
			{
				normal =
				{
					textColor = Color.white
				}
			};

			Texture2D background = new Texture2D(1, 1, TextureFormat.RGBA32, false);
			background.SetPixel(0, 0, new Color(0f, 0f, 0f, 0.72f));
			background.Apply();
			boxStyle.normal.background = background;

			labelStyle = new GUIStyle(GUI.skin.label)
			{
				alignment = TextAnchor.UpperLeft,
				fontSize = 12,
				fontStyle = FontStyle.Bold,
				wordWrap = false,
				clipping = TextClipping.Clip,
				normal =
				{
					textColor = Color.white
				}
			};
		}
	}
}
