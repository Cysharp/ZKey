package com.google.android.apps.inputmethod.libs.mozc.session;

// The class and method names are fixed by libmozc.so (src/android/jni/mozcjni.cc):
// initialize() is resolved by its JNI symbol name and registers the other three natives.
public final class MozcJni {
  static {
    System.loadLibrary("mozc");
  }

  private MozcJni() {}

  public static native boolean initialize();

  // Takes and returns a serialized mozc.commands.Command.
  public static native byte[] evalCommand(byte[] command);

  public static native boolean onPostLoad(String userProfileDirectoryPath, String dataFilePath);

  public static native String getDataVersion();
}
