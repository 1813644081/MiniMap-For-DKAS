using System;
using System.IO;
using System.Text;
using System.Globalization;

namespace SquadMap
{
    internal static class Options
    {
        private static readonly string Folder = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),"ActionSquadMinimap");
        private static readonly string Config = Path.Combine(Folder,"settings.ini");
        public static MapStyle Load()
        {
            var o=new MapStyle();
            try
            {
                if(!File.Exists(Config)) return o;
                foreach(string line in File.ReadLines(Config))
                {
                    string[] pair=line.Split('=');
                    int n;
                    if(pair.Length!=2 || !int.TryParse(pair[1],NumberStyles.None,CultureInfo.InvariantCulture,out n)) continue;
                    switch(pair[0].Trim())
                    {
                        case "Follow": o.Follow=n==1;break;
                        case "Hostages": o.Hostages=n!=0;break;
                        case "Size": if(n>=0 && n<=2) o.Size=n;break;
                        case "Corner": if(n>=0 && n<=3) o.Corner=n;break;
                        case "Opacity": if(n>=0 && n<=2) o.Opacity=n;break;
                    }
                }
            }
            catch(IOException) {}
            catch(UnauthorizedAccessException) {}
            return o;
        }
        public static bool Save(MapStyle o)
        {
            try
            {
                Directory.CreateDirectory(Folder);
                File.WriteAllLines(Config,new[]{"Follow="+(o.Follow?1:0),"Hostages="+(o.Hostages?1:0),
                    "Size="+o.Size, "Corner="+o.Corner, "Opacity="+o.Opacity},Encoding.UTF8);
                return true;
            }
            catch(IOException) { return false; }
            catch(UnauthorizedAccessException) { return false; }
        }
    }
}
