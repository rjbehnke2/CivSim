using System;
using System.IO;
using CivSim.Viewer;
using UnityEditor;
using UnityEngine;

namespace CivSim.Editor
{
    /// <summary>Pictures of the sample cards, a row for each, at several lights and turned over: <c>-batchmode -executeMethod
    /// CivSim.Editor.CardShots.Run -kleioCards &lt;file.png&gt;</c>. It needs graphics: no -nographics.</summary>
    public static class CardShots
    {
        public static void Run()
        {
            int code = 1;
            try
            {
                var args = Environment.GetCommandLineArgs();
                string path = args[Array.IndexOf(args, "-kleioCards") + 1];
                var lights = new[] { new Vector2(0.05f, 0.1f), new Vector2(0.5f, 0.5f), new Vector2(0.95f, 0.9f) };
                Texture2D sheet = null; int w = 0, h = 0;
                for (int c = 0; c < CardView.Samples.Length; c++)
                {
                    var v = new CardView(CardView.Samples[c]);
                    if (!v.Ready) throw new Exception(v.Card.Name + " lacks a picture or the shader");
                    if (sheet == null) { w = v.Picture.width / 2; h = v.Picture.height / 2; sheet = new Texture2D(w * 4, h * CardView.Samples.Length, TextureFormat.RGB24, false); }
                    for (int i = 0; i < 4; i++)
                    {
                        v.Point(lights[Math.Min(i, 2)]);
                        if (i == 3) v.Turn();
                        v.Settle(); v.Draw();
                        var rt = RenderTexture.active = v.Picture;
                        var t = new Texture2D(rt.width, rt.height, TextureFormat.RGBA32, false); t.ReadPixels(new Rect(0, 0, rt.width, rt.height), 0, 0);
                        RenderTexture.active = null;
                        var under = new Color(0.45f, 0.55f, 0.55f);
                        for (int y = 0; y < h; y++) for (int x = 0; x < w; x++) { var p = t.GetPixel(x * 2, y * 2); sheet.SetPixel(i * w + x, (CardView.Samples.Length - 1 - c) * h + y, Color.Lerp(under, p, p.a)); }
                    }
                }
                File.WriteAllBytes(path, sheet.EncodeToPNG());
                code = 0;
            }
            catch (Exception e) { Debug.LogException(e); }
            EditorApplication.Exit(code);
        }
    }
}
