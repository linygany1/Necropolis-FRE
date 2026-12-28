using System.Reflection;
using HarmonyLib;

namespace NecroWorld
{
    // Закрытое поле игры: прочитать и записать.
    class Field<TOwner, TValue>
    {
        readonly FieldInfo info;
        public Field(string name)
        {
            info = AccessTools.Field(typeof(TOwner), name);
            if (info == null) throw new System.MissingFieldException(typeof(TOwner).Name, name);
        }
        public TValue Get(TOwner owner) { return (TValue)info.GetValue(owner); }
        public void Set(TOwner owner, TValue value) { info.SetValue(owner, value); }
    }
}
