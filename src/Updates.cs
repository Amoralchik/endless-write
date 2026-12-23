using System;
using System.Collections.Generic;
using System.IO;
using System.Net;
using System.Text;
using System.Web.Script.Serialization;

namespace Endless
{
    /// <summary>Asks GitHub for the newest version, only when the user presses the button. Never downloads or installs anything.</summary>
    internal static class Updates
    {
        internal const string Project = "https://github.com/Amoralchik/endless-write";
        internal const string Page = Project + "/releases/latest";
        /// <summary>Tests replace this.</summary>
        internal static string Source = "https://api.github.com/repos/Amoralchik/endless-write/releases/latest";

        internal static Version Current { get { return Plain(System.Reflection.Assembly.GetExecutingAssembly().GetName().Version); } }

        /// <summary>1.1.0.0 as 1.1, and 1.1.2.0 as 1.1.2, so that versions compare as people write them.</summary>
        private static Version Plain(Version v) { return v.Build > 0 ? new Version(v.Major, v.Minor, v.Build) : new Version(v.Major, v.Minor); }

        /// <returns>Null when this is no version.</returns>
        internal static Version Parse(string tag)
        {
            Version version;
            return Version.TryParse(tag.Trim().TrimStart('v', 'V'), out version) ? Plain(version) : null;
        }

        /// <summary>Throws InvalidDataException with a message for the user.</summary>
        internal static Version Newest()
        {
            try
            {
                ServicePointManager.SecurityProtocol |= SecurityProtocolType.Tls12;
                HttpWebRequest request = (HttpWebRequest)WebRequest.Create(Source);
                request.UserAgent = "EndlessWrite"; // GitHub refuses requests without one.
                request.Accept = "application/vnd.github+json";
                request.Timeout = request.ReadWriteTimeout = 15000;
                using (WebResponse response = request.GetResponse())
                using (StreamReader reader = new StreamReader(response.GetResponseStream(), Encoding.UTF8))
                {
                    char[] buffer = new char[512 * 1024];
                    int length = reader.ReadBlock(buffer, 0, buffer.Length);
                    Dictionary<string, object> release = new JavaScriptSerializer().DeserializeObject(new string(buffer, 0, length)) as Dictionary<string, object>;
                    object tag;
                    Version version = release != null && release.TryGetValue("tag_name", out tag) && tag is string ? Parse((string)tag) : null;
                    if (version != null) return version;
                }
            }
            catch (WebException error)
            {
                HttpWebResponse response = error.Response as HttpWebResponse;
                if (response != null && ((int)response.StatusCode == 403 || (int)response.StatusCode == 429)) throw new InvalidDataException("GitHub is getting too many questions from your network. Try again in an hour.");
                throw new InvalidDataException(response != null ? "GitHub could not answer. Try again later." : "GitHub could not be reached. Check your internet connection.");
            }
            catch (IOException) { throw new InvalidDataException("The connection was lost. Try again."); }
            catch (ArgumentException) { }
            catch (InvalidOperationException) { }
            throw new InvalidDataException("GitHub gave an answer that makes no sense here. Try again later.");
        }
    }
}
