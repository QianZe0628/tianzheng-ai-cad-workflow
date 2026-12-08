using System;
using System.Collections;
using System.Collections.Generic;
using System.Web.Script.Serialization;

namespace TianzhengNativePlugin
{
    public static class JsonHelper
    {
        private static JavaScriptSerializer CreateSerializer()
        {
            var s = new JavaScriptSerializer();
            s.MaxJsonLength = 64 * 1024 * 1024;
            s.RecursionLimit = 64;
            return s;
        }

        public static string Serialize(object obj)
        {
            return CreateSerializer().Serialize(obj);
        }

        public static Dictionary<string, object> DeserializeDict(string json)
        {
            if (string.IsNullOrWhiteSpace(json))
                return new Dictionary<string, object>();
            var obj = CreateSerializer().DeserializeObject(json);
            var dict = obj as Dictionary<string, object>;
            if (dict != null)
                return dict;
            return new Dictionary<string, object>();
        }

        public static string GetString(Dictionary<string, object> dict, string key, string defVal)
        {
            if (dict == null || !dict.ContainsKey(key) || dict[key] == null)
                return defVal;
            return Convert.ToString(dict[key]);
        }

        public static double GetDouble(Dictionary<string, object> dict, string key, double defVal)
        {
            if (dict == null || !dict.ContainsKey(key) || dict[key] == null)
                return defVal;
            try
            {
                return Convert.ToDouble(dict[key]);
            }
            catch
            {
                return defVal;
            }
        }

        public static int GetInt(Dictionary<string, object> dict, string key, int defVal)
        {
            if (dict == null || !dict.ContainsKey(key) || dict[key] == null)
                return defVal;
            try
            {
                return Convert.ToInt32(dict[key]);
            }
            catch
            {
                return defVal;
            }
        }

        public static bool GetBool(Dictionary<string, object> dict, string key, bool defVal)
        {
            if (dict == null || !dict.ContainsKey(key) || dict[key] == null)
                return defVal;
            try
            {
                return Convert.ToBoolean(dict[key]);
            }
            catch
            {
                return defVal;
            }
        }

        public static List<object> GetList(Dictionary<string, object> dict, string key)
        {
            var list = new List<object>();
            if (dict == null || !dict.ContainsKey(key) || dict[key] == null)
                return list;
            var arr = dict[key] as IEnumerable;
            if (arr != null && !(dict[key] is string))
            {
                foreach (var item in arr)
                    list.Add(item);
            }
            return list;
        }

        public static Dictionary<string, object> GetDict(Dictionary<string, object> dict, string key)
        {
            if (dict == null || !dict.ContainsKey(key) || dict[key] == null)
                return new Dictionary<string, object>();
            var sub = dict[key] as Dictionary<string, object>;
            return sub != null ? sub : new Dictionary<string, object>();
        }
    }
}
