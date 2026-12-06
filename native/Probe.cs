using System;

namespace DesktopBuddy
{
    internal static class Probe
    {
        private static void Main()
        {
            var icons = DesktopIcons.Read();
            Console.WriteLine("ListView=" + DesktopIcons.ListViewHandle + " Root=" + DesktopIcons.DesktopRoot + " Count=" + icons.Count);
            foreach (var icon in icons)
                Console.WriteLine(icon.Name + " | " + icon.Bounds + " | icon " + icon.IconBounds);
            Console.WriteLine("DesktopForeground=" + DesktopIcons.IsDesktopForeground());
        }
    }
}
