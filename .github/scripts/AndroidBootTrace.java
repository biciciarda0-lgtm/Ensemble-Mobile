package com.godot.game;

import android.app.Activity;
import android.app.ActivityManager;
import android.app.ApplicationExitInfo;
import android.os.Build;
import android.util.Log;
import java.io.File;
import java.io.FileOutputStream;
import java.nio.charset.StandardCharsets;

// Keep a compact native-side timeline even when Mono never starts.
public final class BootTrace {
    private static boolean begun = false;
    static synchronized void begin(Activity a) {
        if (begun) return;
        begun = true;
        try {
            File current = new File(a.getFilesDir(), "boot_native.txt");
            File previous = new File(a.getFilesDir(), "boot_native_previous.txt");
            if (current.exists()) {
                if (previous.exists()) previous.delete();
                current.renameTo(previous);
            }
        } catch (Exception ignored) {}
        mark(a, "activity onCreate begin");
        if (Build.VERSION.SDK_INT >= 30) {
            try {
                ActivityManager am = a.getSystemService(ActivityManager.class);
                if (am != null) for (ApplicationExitInfo x : am.getHistoricalProcessExitReasons(a.getPackageName(), 0, 3))
                    mark(a, "previous exit reason=" + x.getReason() + " status=" + x.getStatus() + " at=" + x.getTimestamp());
            } catch (Exception e) { mark(a, "exit history unavailable"); }
        }
    }
    public static void godotReady(Activity a) {
        begin(a);
        mark(a, "GDScript autoload reached Java");
    }
    static synchronized void mark(Activity a, String stage) {
        String line = System.currentTimeMillis() + " " + stage + "\n";
        Log.i("FORMNIX_BOOT", line);
        try (FileOutputStream out = new FileOutputStream(new File(a.getFilesDir(), "boot_native.txt"), true)) {
            out.write(line.getBytes(StandardCharsets.UTF_8));
            out.getFD().sync();
        } catch (Exception ignored) {}
    }
}
