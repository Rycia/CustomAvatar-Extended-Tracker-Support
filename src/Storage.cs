using System;
using System.Collections.Generic;
using System.Reflection;
using Newtonsoft.Json;
using Newtonsoft.Json.Serialization;

namespace Rycia.ExtendedTracking
{
    // Unity's player serializer can emit {} for external plugin types. Serialize
    // public fields only, including Pose, Quaternion and Vector3 components.
    internal sealed class Storage : DefaultContractResolver
    {
        static readonly JsonSerializerSettings settings = new JsonSerializerSettings
        {
            ContractResolver = new Storage(), Formatting = Formatting.Indented
        };

        protected override List<MemberInfo> GetSerializableMembers(Type type) =>
            new List<MemberInfo>(type.GetFields(BindingFlags.Public | BindingFlags.Instance));

        internal static T Read<T>(string json) => JsonConvert.DeserializeObject<T>(json,settings);
        internal static string Write(object data) => JsonConvert.SerializeObject(data,settings);
    }
}
