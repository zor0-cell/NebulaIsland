using System;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Shapes;

namespace NebulaIsland
{
    // An original little pet in the mini island: a round fluffy cloud with ears.
    // Sleeps when you're away, wakes when you come back, dances when music plays.
    public partial class IslandWindow
    {
        Canvas pet; TranslateTransform petMove; ScaleTransform petSquash; Ellipse petEyeL, petEyeR; Path petLidL, petLidR; TextBlock petZ;
        string petState = "awake"; DateTime petBlink = DateTime.Now.AddSeconds(3); double petT;

        [StructLayout(LayoutKind.Sequential)] struct LASTINPUT { public uint cbSize; public uint dwTime; }
        [DllImport("user32.dll")] static extern bool GetLastInputInfo(ref LASTINPUT p);
        static double IdleSeconds() { var l = new LASTINPUT { cbSize = 8 }; return GetLastInputInfo(ref l) ? (Environment.TickCount - (int)l.dwTime) / 1000.0 : 0; }

        UIElement MakePet()
        {
            pet = new Canvas { Width = 26, Height = 20, Margin = new Thickness(0, 0, 8, 0), VerticalAlignment = VerticalAlignment.Center, ClipToBounds = false };
            petMove = new TranslateTransform(); petSquash = new ScaleTransform(1, 1, 11, 18);
            var g = new TransformGroup(); g.Children.Add(petSquash); g.Children.Add(petMove);
            var body = new Canvas { RenderTransform = g };
            BuildPetBody(body);
            pet.Children.Add(body);
            petZ = new TextBlock { Text = "z", FontSize = 8, FontWeight = FontWeights.Bold, Foreground = Dim, Visibility = Visibility.Collapsed }; Canvas.SetLeft(petZ, 21); Canvas.SetTop(petZ, -3);
            pet.Children.Add(petZ);
            return pet;
        }

        string PetText()
        {
            var n = PetName;
            return petState == "sleep" ? n + " спит" : null;
        }

        void UpdatePet()
        {
            if (pet == null || !pet.IsVisible) return;
            petT += 1 / 60.0;
            var music = media.State.Has && media.State.Playing;
            var st = music ? "dance" : IdleSeconds() > 90 || DateTime.Now.Hour < 6 ? "sleep" : "awake";
            if (st != petState) { if (petState == "sleep" && st == "awake") petJustWoke = true; petState = st; if (miniText != null && miniMode == "time") UpdateMini(); }
            bool closed = st == "sleep";
            if (st == "awake" && DateTime.Now > petBlink) { closed = true; if (DateTime.Now > petBlink.AddMilliseconds(140)) petBlink = DateTime.Now.AddSeconds(2.5 + Random.Shared.NextDouble() * 3); }
            if (st == "dance") closed = curPeak > .55;
            var eyes = closed ? Visibility.Collapsed : Visibility.Visible;
            petEyeL.Visibility = petEyeR.Visibility = eyes;
            petLidL.Visibility = petLidR.Visibility = closed ? Visibility.Visible : Visibility.Collapsed;
            petZ.Visibility = st == "sleep" ? Visibility.Visible : Visibility.Collapsed;
            if (st == "sleep")
            {
                var br = Math.Sin(petT * 1.6);
                petSquash.ScaleY = 0.94 + br * 0.04; petSquash.ScaleX = 1.03 - br * 0.02; petMove.X = 0; petMove.Y = 1.5;
                var zp = (petT * 0.5) % 1; Canvas.SetTop(petZ, -2 - zp * 8); Canvas.SetLeft(petZ, 21 + zp * 4); petZ.Opacity = 1 - zp;
            }
            else if (st == "dance")
            {
                var beat = Math.Clamp(curPeak, 0, 1);
                petMove.Y = -beat * 5; petMove.X = Math.Sin(petT * 6) * 2;
                petSquash.ScaleY = 1 + beat * 0.12; petSquash.ScaleX = 1 - beat * 0.06;
            }
            else
            {
                petMove.Y = petSpeech != null ? -Math.Abs(Math.Sin(petT * 11)) * 1.6 : Math.Sin(petT * 2) * 0.8; petMove.X = 0; petSquash.ScaleX = petSquash.ScaleY = 1;
                try
                {
                    var m = System.Windows.Forms.Control.MousePosition; var p = pet.PointToScreen(new Point(11, 10));
                    double dx = Math.Clamp((m.X - p.X) / 300, -1, 1), dy = Math.Clamp((m.Y - p.Y) / 300, -1, 1);
                    Canvas.SetLeft(petEyeL, petEyeLX + dx); Canvas.SetLeft(petEyeR, petEyeRX + dx); Canvas.SetTop(petEyeL, petEyeY + dy * .7); Canvas.SetTop(petEyeR, petEyeY + dy * .7);
                }
                catch { }
            }
        }
    }
}
