package org.ensemble;

import android.app.Activity;
import android.view.*;
import android.os.Build;
import android.util.Log;

// Called from the Godot render thread on setting changes and resume.
public final class FramePolicy {
    private static volatile int thermal = -1;
    private static volatile int mode = -1;
    private static volatile float maxRate = 0f;
    private static volatile boolean delivered;
    public static float getMaxRate() { return maxRate; }
    public static void markPhase(int phase) {
        if (Build.VERSION.SDK_INT >= 29 && android.os.Trace.isEnabled())
            android.os.Trace.setCounter("FORMNIX benchmark", (long) phase);
    }
    public static int getMode() { return mode; }
    public static boolean wasDelivered() { return delivered; }
    public static void sample(Activity activity) {
        if (activity == null || activity.isDestroyed()) return;
        try {
            if (Build.VERSION.SDK_INT >= 29) {
                android.os.PowerManager pm = activity.getSystemService(android.os.PowerManager.class);
                thermal = pm == null ? -1 : pm.getCurrentThermalStatus();
            }
            if (Build.VERSION.SDK_INT >= 31) {
                android.app.GameManager gm = activity.getSystemService(android.app.GameManager.class);
                mode = gm == null ? -1 : gm.getGameMode();
            }
        } catch (RuntimeException ex) {
            thermal = -1;
            mode = -1;
        }
    }
    public static int getThermal() { return thermal; }
    public static void request(Activity activity, int fps) {
        delivered = false;
        if (activity == null || activity.isFinishing() || activity.isDestroyed()) return;
        activity.runOnUiThread(() -> {
            try {
                if (Build.VERSION.SDK_INT >= 29) {
                    android.os.PowerManager pm = activity.getSystemService(android.os.PowerManager.class);
                    if (pm != null) thermal = pm.getCurrentThermalStatus();
                }
                Window window = activity.getWindow();
                View root = window.getDecorView();
                if (!activity.hasWindowFocus() || !root.isAttachedToWindow() || !root.isShown() || activity.isDestroyed()) {
                    Log.i("EnsembleHz", "Deferred refresh request while surface is detached");
                    return;
                }
                // Avoid changing display mode while Android is rebuilding the swapchain.
                if (Build.VERSION.SDK_INT >= 30 && !hasSurface(root)) {
                    Log.i("EnsembleHz", "Deferred display change until surface creation");
                    return;
                }
                Display screen = root.getDisplay();
                if (screen == null || Build.VERSION.SDK_INT < 23) return;
                Display.Mode current = screen.getMode();
                float highest = current.getRefreshRate(), match = 0;
                for (Display.Mode mode : screen.getSupportedModes()) {
                    if (mode.getPhysicalWidth()!=current.getPhysicalWidth() ||
                        mode.getPhysicalHeight()!=current.getPhysicalHeight()) continue;
                    float hz = mode.getRefreshRate();
                    highest = Math.max(highest,hz);
                    if (Math.abs(hz-fps)<1) match=hz;
                }
                maxRate = highest;
                float target = fps<=0 ? highest : Math.min(fps,highest);
                WindowManager.LayoutParams flags = window.getAttributes();
                float preference = match>0 ? match : highest;
                // For a software cap prefer a clean multiple at native resolution.
                if (fps>0 && match==0) {
                    float multiple=0;
                    for (Display.Mode mode : screen.getSupportedModes()) {
                        if (mode.getPhysicalWidth()!=current.getPhysicalWidth() ||
                            mode.getPhysicalHeight()!=current.getPhysicalHeight()) continue;
                        float rate=mode.getRefreshRate();
                        if (Math.abs(rate - Math.round(rate/fps)*fps)<.51f) multiple=Math.max(rate,multiple);
                    }
                    if (multiple>0) preference=multiple;
                }
                int chosen = 0;
                for (Display.Mode mode : screen.getSupportedModes()) {
                    if (mode.getPhysicalWidth()==current.getPhysicalWidth() &&
                        mode.getPhysicalHeight()==current.getPhysicalHeight() &&
                        Math.abs(mode.getRefreshRate()-preference)<.51f) {
                        chosen=mode.getModeId();
                        break;
                    }
                }
                if (Math.abs(flags.preferredRefreshRate-preference) > .1f ||
                        flags.preferredDisplayModeId!=chosen) {
                    flags.preferredDisplayModeId=chosen;
                    flags.preferredRefreshRate = preference;
                    window.setAttributes(flags);
                }
                delivered = Build.VERSION.SDK_INT < 30 || vote(root,preference);
                Log.i("EnsembleHz","request="+fps+" target="+target+" preferred="+preference+" active="+screen.getRefreshRate()+" thermal="+thermal);
            } catch (RuntimeException e) { Log.w("EnsembleHz","Display preference unavailable",e); }
        });
    }
    private static boolean hasSurface(View v) {
        if (!v.isAttachedToWindow() || !v.isShown()) return false;
        if (v instanceof SurfaceView) {
            Surface surface = ((SurfaceView)v).getHolder().getSurface();
            return surface != null && surface.isValid();
        }
        if (v instanceof ViewGroup) {
            ViewGroup group = (ViewGroup)v;
            for (int i=0; i<group.getChildCount(); i++)
                if (hasSurface(group.getChildAt(i))) return true;
        }
        return false;
    }
    private static boolean vote(View v,float hz) {
        if (!v.isAttachedToWindow() || !v.isShown()) return false;
        if(v instanceof SurfaceView) {
            Surface s=((SurfaceView)v).getHolder().getSurface();
            if (s == null || !s.isValid()) {
                Log.w("EnsembleHz", "Frame-rate vote skipped for invalid surface");
                return false;
            }
            s.setFrameRate(hz, Surface.FRAME_RATE_COMPATIBILITY_DEFAULT);
            return true;
        } else if(v instanceof ViewGroup) {
            ViewGroup g=(ViewGroup)v;
            for(int i=0;i<g.getChildCount();i++) if (vote(g.getChildAt(i),hz)) return true;
        }
        return false;
    }
}
