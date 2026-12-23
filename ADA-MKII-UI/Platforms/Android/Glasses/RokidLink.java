package io.github.justiphi.ada.glasses;

import android.app.Activity;
import android.content.Context;
import android.content.Intent;
import android.util.Pair;

import com.rokid.cxr.link.CXRLink;
import com.rokid.cxr.link.callbacks.IAudioStreamCbk;
import com.rokid.cxr.link.callbacks.ICXRLinkCbk;
import com.rokid.cxr.link.callbacks.ICustomViewCbk;
import com.rokid.cxr.link.utils.CxrDefs;
import com.rokid.cxr.link.utils.GlassInfo;
import com.rokid.sprite.aiapp.externalapp.auth.AuthResult;
import com.rokid.sprite.aiapp.externalapp.auth.AuthorizationHelper;
import com.rokid.sprite.aiapp.externalapp.auth.GlassPermission;

/**
 * The few calls ADA makes into Rokid's CXR-L kit, and nothing else. All decisions
 * are in RokidGlasses.cs.
 *
 * In Java because the kit is not usable from C# directly: it is Kotlin with its
 * internals renamed, which a generated binding chokes on. This class is plain
 * enough to bind by itself.
 */
public final class RokidLink {

    /** Called on whatever thread the kit happens to use. */
    public interface Listener {
        /** The Hi Rokid app accepted or dropped us. */
        void onHost(boolean connected);

        /** The glasses are, or are no longer, connected to the Hi Rokid app. */
        void onGlasses(boolean connected);

        void onBattery(int percent);

        void onWorn(boolean worn);

        /** Rokid's own assistant started or finished using the glasses. */
        void onAssistant(boolean active);

        void onViewOpened();

        void onViewClosed();

        void onViewFailed(int code, String message);

        void onAudio(byte[] data, int offset, int length);

        void onAudioRunning(boolean running);

        void onAudioFailed(int code, String message);
    }

    private final CXRLink link;

    public RokidLink(Context context, final Listener listener) {
        link = new CXRLink(context);
        link.configCXRSession(new CxrDefs.CXRSession(CxrDefs.CXRSessionType.CUSTOMVIEW));

        link.setCXRLinkCbk(new ICXRLinkCbk() {
            @Override public void onCXRLConnected(boolean connected) { listener.onHost(connected); }
            @Override public void onGlassBtConnected(boolean connected) { listener.onGlasses(connected); }
            @Override public void onGlassDeviceInfo(GlassInfo info) {
                if (info != null) {
                    listener.onBattery(info.getBatteryLevel());
                }
            }
            @Override public void onGlassWearingStatus(boolean worn) { listener.onWorn(worn); }
            @Override public void onGlassAiAssistStart() { listener.onAssistant(true); }
            @Override public void onGlassAiAssistStop() { listener.onAssistant(false); }
            @Override public void onGlassAiInterrupt(boolean interrupted) { }
            @Override public void onGlassLauncherResume() { }
        });

        link.setCXRCustomViewCbk(new ICustomViewCbk() {
            @Override public void onCustomViewOpened() { listener.onViewOpened(); }
            @Override public void onCustomViewUpdated() { }
            @Override public void onCustomViewClosed() { listener.onViewClosed(); }
            @Override public void onCustomViewIconsSent() { }
            @Override public void onCustomViewError(int code, String message) { listener.onViewFailed(code, message); }
        });

        link.setCXRAudioCbk(new IAudioStreamCbk() {
            @Override public void onAudioReceived(byte[] data, int offset, int length) { listener.onAudio(data, offset, length); }
            @Override public void onAudioError(int code, String message) { listener.onAudioFailed(code, message); }
            @Override public void onAudioStreamStateChanged(boolean running) { listener.onAudioRunning(running); }
        });
    }

    /** Whether a new enough Rokid app, global or Chinese, is on this phone. */
    public static boolean hasHost(Activity activity) {
        return AuthorizationHelper.INSTANCE.isRequiredHiRokidInstalled(activity)
            || AuthorizationHelper.INSTANCE.isRequiredRokidAppInstalled(activity);
    }

    /**
     * Asks to use the glasses. If the user has approved before, the answer is
     * returned at once; otherwise this returns null, their app opens to ask, and
     * the answer arrives at the activity under the request code. Needed once in
     * every run of the app, since the kit remembers the approval only in memory.
     */
    public static Intent authorize(Activity activity, int requestCode) {
        Pair<Integer, Intent> known = AuthorizationHelper.INSTANCE.requestAuthorization(
            activity, new GlassPermission[] { GlassPermission.MICROPHONE }, requestCode);

        return known == null ? null : known.second;
    }

    /** The approval in an answer, or null if it was refused. */
    public static String readApproval(int resultCode, Intent answer) {
        AuthResult result = AuthorizationHelper.INSTANCE.parseAuthorizationResult(resultCode, answer);

        return result instanceof AuthResult.AuthSuccess ? ((AuthResult.AuthSuccess) result).getToken() : null;
    }

    public boolean connect(String approval) { return link.connect(approval); }

    public void disconnect() { link.disconnect(); }

    public boolean openView(String view) { return link.customViewOpen(view); }

    public boolean updateView(String changes) { return link.customViewUpdate(changes); }

    public boolean closeView() { return link.customViewClose(); }

    /** Codec 1 is 16 kHz mono 16-bit PCM. */
    public boolean startAudio() { return link.startAudioStream(1); }

    public boolean stopAudio() { return link.stopAudioStream(); }
}
