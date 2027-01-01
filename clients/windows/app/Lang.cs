using System;
using System.IO;
using System.Reflection;
using System.Globalization;
using System.Collections.Generic;
using System.Linq;
using System.Text;
namespace Wavernix {
    internal static class Lang {
        static Dictionary<string,string> Read(string code) {
            var result=new Dictionary<string,string>();
            using(var file=Assembly.GetExecutingAssembly().GetManifestResourceStream("Wavernix."+code+".lang"))
            using(var reader=new StreamReader(file,new UTF8Encoding(false,true))) {
                string line;
                while((line=reader.ReadLine())!=null) {
                    int i=line.IndexOf('=');
                    if(i<1 || line[i+1]!='"' || !line.EndsWith("\"")) throw new InvalidDataException();
                    result.Add(line.Substring(0,i),line.Substring(i+2,line.Length-i-3).Replace("\\n","\n"));
                }
            }
            return result;
        }
        static readonly Dictionary<string,string> Ru=Read("ru"),En=Read("en");
        internal static string Choose(string saved,string os) {
            return saved=="ru" || saved=="en" ? saved : os=="ru" ? "ru":"en";
        }
        internal static string Code=Choose(null,CultureInfo.CurrentUICulture.TwoLetterISOLanguageName);
        internal static Dictionary<string,string> Values { get {return Code=="ru"?Ru:En;} }
        internal static string T(string key) { return Values[key]; }
        // Only generated status/validation text, never user fields or profile names.
        internal static string Reword(string message,string old) {
            if(old==Code || String.IsNullOrEmpty(message)) return message;
            var from=old=="ru"?Ru:En;
            var keys=from.Keys.OrderByDescending(k=>from[k].Length).ToArray();
            var text=new StringBuilder();
            for(int i=0;i<message.Length;) {
                string k=keys.FirstOrDefault(id=>String.CompareOrdinal(message,i,from[id],0,from[id].Length)==0);
                if(k==null) text.Append(message[i++]);
                else { text.Append(T(k)); i+=from[k].Length; }
            }
            return text.ToString();
        }
    }
}
