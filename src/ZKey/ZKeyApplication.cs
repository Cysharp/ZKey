using Android.App;
using Android.Runtime;

namespace ZKey;

// The process starts here, whichever of the keyboard and the screens comes first.
[Application(Name = "com.cysharp.zkey.ZKeyApplication")]
public sealed class ZKeyApplication : Application
{
    public ZKeyApplication(IntPtr handle, JniHandleOwnership transfer) : base(handle, transfer)
    {
    }

    public override void OnCreate()
    {
        base.OnCreate();
        // ZKey.Core knows nothing of Android: what it has to report goes to the system log.
        CoreLog.Sink = static (tag, message) => Android.Util.Log.Warn(tag, message);
    }
}
