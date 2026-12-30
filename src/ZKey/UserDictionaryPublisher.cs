using Android.Content;
using ZKey.Mozc;

namespace ZKey;

static class UserDictionaryPublisher
{
    // Hands the enabled dictionaries to Mozc, and tells the keyboard. Mozc reads the file
    // again in the background; the engine is loaded when it was not yet.
    public static void Publish(this UserDictionaryStore store, Context context)
    {
        store.WriteForMozc();
        MozcSession.EnsureEngine(context);
        MozcSession.ReloadUserDictionary();
        UserDictionaryStore.NotifyChanged();
    }
}
