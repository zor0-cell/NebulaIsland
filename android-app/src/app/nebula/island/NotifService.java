package app.nebula.island;

import android.app.Notification;
import android.app.PendingIntent;
import android.content.pm.PackageManager;
import android.os.Bundle;
import android.service.notification.NotificationListenerService;
import android.service.notification.StatusBarNotification;
import org.json.JSONObject;
import java.util.concurrent.ExecutorService;
import java.util.concurrent.Executors;

/** Sends the phone's notifications and calls to the island. Answer/decline pressed on the island press the call's own buttons here. */
public class NotifService extends NotificationListenerService {
    final ExecutorService net = Executors.newSingleThreadExecutor();
    String lastSig = ""; long lastAt; volatile String callKey;

    @Override public void onNotificationPosted(StatusBarNotification sbn) {
        try {
            if (sbn.getPackageName().equals(getPackageName())) return;
            Notification n = sbn.getNotification();
            if ((n.flags & Notification.FLAG_GROUP_SUMMARY) != 0) return;
            boolean call = Notification.CATEGORY_CALL.equals(n.category);
            if (!call && (n.flags & Notification.FLAG_ONGOING_EVENT) != 0) return; // music, navigation, downloads
            if (!call && (Notification.CATEGORY_TRANSPORT.equals(n.category) || Notification.CATEGORY_PROGRESS.equals(n.category) || Notification.CATEGORY_SERVICE.equals(n.category))) return;
            Bundle ex = n.extras;
            String title = str(ex.getCharSequence(Notification.EXTRA_TITLE));
            String text = str(ex.getCharSequence(Notification.EXTRA_BIG_TEXT)); if (text.isEmpty()) text = str(ex.getCharSequence(Notification.EXTRA_TEXT));
            if (title.isEmpty() && text.isEmpty()) return;
            String sig = sbn.getPackageName() + title + text;
            if (sig.equals(lastSig) && System.currentTimeMillis() - lastAt < 4000) return;
            lastSig = sig; lastAt = System.currentTimeMillis();
            String app;
            try { PackageManager pm = getPackageManager(); app = pm.getApplicationLabel(pm.getApplicationInfo(sbn.getPackageName(), 0)).toString(); } catch (Exception e) { app = sbn.getPackageName(); }
            JSONObject j = new JSONObject().put("app", app).put("title", title).put("text", text).put("call", call).put("key", sbn.getKey());
            final byte[] body = j.toString().getBytes("UTF-8");
            if (call) callKey = sbn.getKey();
            net.execute(() -> {
                String b = Pc.base(this), t = Pc.token(this); if (t == null) return;
                String r = b == null ? null : Pc.post(b + "/api/notify?t=" + t, "application/json", body, 3000);
                if (r == null) { b = Pc.find(this); if (b != null) Pc.post(b + "/api/notify?t=" + t, "application/json", body, 3000); }
                if (call) waitForCommand(sbn.getKey());
            });
        } catch (Exception ignored) { }
    }

    @Override public void onNotificationRemoved(StatusBarNotification sbn) {
        if (sbn.getKey().equals(callKey)) {
            callKey = null;
            net.execute(() -> { String b = Pc.base(this), t = Pc.token(this); if (b != null && t != null) Pc.post(b + "/api/notify?t=" + t, "application/json", "{\"ended\":true}".getBytes(), 3000); });
        }
    }

    // While a call is ringing, ask the island once a second whether "answer" or "decline" was pressed.
    void waitForCommand(String key) {
        String b = Pc.base(this), t = Pc.token(this); if (b == null || t == null) return;
        long end = System.currentTimeMillis() + 45000;
        while (System.currentTimeMillis() < end && key.equals(callKey)) {
            String r = Pc.get(b + "/api/cmd?t=" + t, 2000);
            if (r != null && r.contains("\"cmd\":\"")) {
                try { String cmd = new JSONObject(r).optString("cmd"); if (!cmd.isEmpty()) { press(key, cmd.equals("answer")); return; } } catch (Exception ignored) { }
            }
            try { Thread.sleep(900); } catch (InterruptedException e) { return; }
        }
    }

    void press(String key, boolean answer) {
        try {
            for (StatusBarNotification s : getActiveNotifications()) {
                if (!s.getKey().equals(key)) continue;
                Notification.Action[] acts = s.getNotification().actions; if (acts == null) return;
                String[] words = answer ? new String[]{"ответ", "принять", "answer", "accept"} : new String[]{"отклон", "сброс", "заверш", "decline", "reject", "hang", "dismiss"};
                for (Notification.Action a : acts) {
                    String l = str(a.title).toLowerCase();
                    for (String w : words) if (l.contains(w)) { a.actionIntent.send(); return; }
                }
                // Typical order: decline first, answer last
                PendingIntent pi = answer ? acts[acts.length - 1].actionIntent : acts[0].actionIntent; pi.send();
            }
        } catch (Exception ignored) { }
    }

    static String str(CharSequence c) { return c == null ? "" : c.toString().trim(); }
}
