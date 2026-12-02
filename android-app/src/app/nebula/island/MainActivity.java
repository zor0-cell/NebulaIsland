package app.nebula.island;

import android.Manifest;
import android.app.Activity;
import android.app.DownloadManager;
import android.app.Notification;
import android.app.NotificationChannel;
import android.app.NotificationManager;
import android.content.ClipData;
import android.content.ClipboardManager;
import android.content.ComponentName;
import android.content.Context;
import android.content.Intent;
import android.database.Cursor;
import android.graphics.Color;
import android.net.Uri;
import android.os.Build;
import android.os.Bundle;
import android.os.Environment;
import android.os.Handler;
import android.os.Looper;
import android.provider.OpenableColumns;
import android.provider.Settings;
import android.view.View;
import android.view.Window;
import android.webkit.JavascriptInterface;
import android.webkit.ValueCallback;
import android.webkit.WebChromeClient;
import android.webkit.WebSettings;
import android.webkit.WebView;
import android.webkit.WebViewClient;
import android.widget.Toast;
import java.io.InputStream;
import java.io.OutputStream;
import java.net.HttpURLConnection;
import java.net.URL;
import java.net.URLEncoder;
import java.util.ArrayList;

public class MainActivity extends Activity {
    WebView web; String base; final Handler ui = new Handler(Looper.getMainLooper());
    ValueCallback<Uri[]> fileCb; final ArrayList<Uri> pending = new ArrayList<>(); boolean connecting;

    @Override protected void onCreate(Bundle b) {
        super.onCreate(b);
        Window w = getWindow(); w.setStatusBarColor(Color.rgb(11, 12, 20)); w.setNavigationBarColor(Color.rgb(11, 12, 20));
        web = new WebView(this); web.setBackgroundColor(Color.rgb(11, 12, 20));
        WebSettings s = web.getSettings();
        s.setJavaScriptEnabled(true); s.setDomStorageEnabled(true); s.setUserAgentString(s.getUserAgentString() + " NebulaApp/1.0");
        web.addJavascriptInterface(new Bridge(), "NebulaNative");
        web.setWebViewClient(new WebViewClient() {
            @Override public boolean shouldOverrideUrlLoading(WebView v, String url) {
                if (url.startsWith("nebula:")) { Pc.pair(MainActivity.this, url); connect(); return true; }
                return false;
            }
            @Override public void onReceivedError(WebView v, int code, String d, String url) { if (url != null && url.equals(v.getUrl())) showNotFound(); }
        });
        web.setWebChromeClient(new WebChromeClient() {
            @Override public boolean onShowFileChooser(WebView v, ValueCallback<Uri[]> cb, FileChooserParams p) {
                if (fileCb != null) fileCb.onReceiveValue(null);
                fileCb = cb;
                Intent i = new Intent(Intent.ACTION_GET_CONTENT).addCategory(Intent.CATEGORY_OPENABLE).setType("*/*").putExtra(Intent.EXTRA_ALLOW_MULTIPLE, true);
                try { startActivityForResult(Intent.createChooser(i, "Файлы на компьютер"), 7); } catch (Exception e) { fileCb = null; return false; }
                return true;
            }
        });
        web.setDownloadListener((url, ua, cd, mime, len) -> download(url));
        setContentView(web);
        if (Build.VERSION.SDK_INT >= 33) requestPermissions(new String[]{Manifest.permission.POST_NOTIFICATIONS}, 1);
        handle(getIntent());
    }

    @Override protected void onNewIntent(Intent i) { super.onNewIntent(i); handle(i); }

    @Override protected void onActivityResult(int req, int res, Intent data) {
        if (req != 7 || fileCb == null) return;
        Uri[] r = null;
        if (res == RESULT_OK && data != null) {
            if (data.getClipData() != null) { r = new Uri[data.getClipData().getItemCount()]; for (int i = 0; i < r.length; i++) r[i] = data.getClipData().getItemAt(i).getUri(); }
            else if (data.getData() != null) r = new Uri[]{data.getData()};
        }
        fileCb.onReceiveValue(r); fileCb = null;
    }

    @Override public void onBackPressed() { if (web.canGoBack()) web.goBack(); else super.onBackPressed(); }

    void handle(Intent i) {
        if (i == null) { connect(); return; }
        if (Intent.ACTION_VIEW.equals(i.getAction()) && i.getData() != null) Pc.pair(this, i.getData().toString());
        if (Intent.ACTION_SEND.equals(i.getAction())) {
            Uri u = i.getParcelableExtra(Intent.EXTRA_STREAM);
            if (u != null) pending.add(u);
            else { String text = i.getStringExtra(Intent.EXTRA_TEXT); if (text != null) sendText(text); }
        }
        if (Intent.ACTION_SEND_MULTIPLE.equals(i.getAction())) { ArrayList<Uri> l = i.getParcelableArrayListExtra(Intent.EXTRA_STREAM); if (l != null) pending.addAll(l); }
        connect();
    }

    void connect() {
        if (Pc.token(this) == null) { showWelcome(); return; }
        if (connecting) return; connecting = true;
        web.loadDataWithBaseURL(null, page("<div class=sp></div><h2>Ищу компьютер…</h2><p>Остров должен быть запущен, связь с телефоном включена.</p>"), "text/html", "utf-8", null);
        new Thread(() -> {
            String b = Pc.find(this);
            ui.post(() -> {
                connecting = false; base = b;
                if (b == null) { showNotFound(); return; }
                web.loadUrl(b + "/?t=" + Pc.token(this));
                if (!pending.isEmpty()) { ArrayList<Uri> l = new ArrayList<>(pending); pending.clear(); upload(l); }
            });
        }).start();
    }

    String page(String body) {
        return "<!doctype html><meta name=viewport content='width=device-width,initial-scale=1'>"
            + "<style>:root{--vio:#7c6cff;--blu:#56aaff;--grad:linear-gradient(135deg,#7c6cff,#56aaff);--bg:#0a0916;--line:rgba(255,255,255,.12);--inset:rgba(10,9,24,.55)}"
            + "body{margin:0;min-height:100vh;font-family:system-ui,-apple-system,sans-serif;color:#f2f2f5;padding:28px 22px;background:var(--bg);background-image:radial-gradient(1200px 600px at 50% -200px,rgba(124,108,255,.22),transparent 70%);background-attachment:fixed}"
            + "h1{font-size:24px;margin:6px 0 10px}h2{font-size:19px}p{color:#9a9ec4;line-height:1.45}"
            + "button{background:var(--grad);color:#fff;border:0;border-radius:14px;padding:14px;font-size:16px;font-weight:600;width:100%;margin-top:10px;box-shadow:0 4px 16px rgba(124,108,255,.35)}"
            + ".g{background:rgba(32,28,66,.55);box-shadow:none;border:1px solid var(--line)}"
            + "input{width:100%;box-sizing:border-box;border-radius:14px;border:1px solid var(--line);background:var(--inset);color:#fff;padding:13px;font-size:15px}"
            + ".sp{width:34px;height:34px;border:3px solid rgba(255,255,255,.12);border-top-color:var(--vio);border-radius:50%;animation:r 1s linear infinite;margin:40px 0 10px}@keyframes r{to{transform:rotate(1turn)}}"
            + ".i{display:inline-block;background:var(--grad);border-radius:20px;padding:10px 22px;margin:20px 0;box-shadow:0 8px 40px rgba(124,108,255,.45)}</style>" + body;
    }
    void showWelcome() {
        web.loadDataWithBaseURL(null, page("<div class=i>✳ Остров</div><h1>Подключи компьютер</h1>"
            + "<p>1. На компьютере открой остров → вкладка <b>«Телефон»</b> и включи связь.<br>2. Отсканируй QR-код камерой телефона.<br>3. На открывшейся странице нажми <b>«Открыть в приложении»</b>.</p>"
            + "<p>Или вставь ссылку с острова (кнопка «Копировать ссылку»):</p><input id=l placeholder='http://192.168…/?t=…'><button onclick=\"NebulaNative.pair(document.getElementById('l').value)\">Подключить</button>"
            + "<button class=g onclick=\"document.getElementById('l').value=NebulaNative.paste()\">Вставить из буфера</button>"), "text/html", "utf-8", null);
    }
    void showNotFound() {
        web.loadDataWithBaseURL(null, page("<h1>Компьютер не найден</h1><p>Проверь, что:<br>• остров на компьютере запущен и связь включена;<br>• телефон в той же сети Wi-Fi, что и компьютер.<br><br>Не дома? Включи на острове «Везде · через интернет», отсканируй новый код и нажми «Открыть в приложении».</p>"
            + "<button onclick='NebulaNative.retry()'>Попробовать снова</button><button class=g onclick='NebulaNative.unpair()'>Подключить заново</button>"), "text/html", "utf-8", null);
    }

    // ---------- files ----------
    void download(String url) {
        try {
            Uri u = Uri.parse(url); String name = u.getQueryParameter("n"); if (name == null || name.isEmpty()) name = "file";
            DownloadManager.Request r = new DownloadManager.Request(u).setTitle(name).setDescription("С компьютера")
                .setNotificationVisibility(DownloadManager.Request.VISIBILITY_VISIBLE_NOTIFY_COMPLETED)
                .setDestinationInExternalPublicDir(Environment.DIRECTORY_DOWNLOADS, name);
            ((DownloadManager) getSystemService(DOWNLOAD_SERVICE)).enqueue(r);
            Toast.makeText(this, "Скачиваю: " + name, Toast.LENGTH_SHORT).show();
        } catch (Exception e) { Toast.makeText(this, "Не получилось скачать", Toast.LENGTH_SHORT).show(); }
    }

    String nameOf(Uri u) {
        String n = null; long[] size = {-1};
        try (Cursor c = getContentResolver().query(u, null, null, null, null)) {
            if (c != null && c.moveToFirst()) { int i = c.getColumnIndex(OpenableColumns.DISPLAY_NAME); if (i >= 0) n = c.getString(i); }
        } catch (Exception ignored) { }
        return n != null ? n : (u.getLastPathSegment() != null ? u.getLastPathSegment() : "file");
    }
    long sizeOf(Uri u) {
        try (Cursor c = getContentResolver().query(u, null, null, null, null)) {
            if (c != null && c.moveToFirst()) { int i = c.getColumnIndex(OpenableColumns.SIZE); if (i >= 0 && !c.isNull(i)) return c.getLong(i); }
        } catch (Exception ignored) { }
        return -1;
    }

    void upload(ArrayList<Uri> list) {
        final String b = base, t = Pc.token(this); if (b == null) return;
        NotificationManager nm = (NotificationManager) getSystemService(NOTIFICATION_SERVICE);
        if (Build.VERSION.SDK_INT >= 26) nm.createNotificationChannel(new NotificationChannel("send", "Отправка на компьютер", NotificationManager.IMPORTANCE_LOW));
        new Thread(() -> {
            int ok = 0;
            for (Uri u : list) {
                String name = nameOf(u); long size = sizeOf(u);
                Notification.Builder nb = Build.VERSION.SDK_INT >= 26 ? new Notification.Builder(this, "send") : new Notification.Builder(this);
                nb.setSmallIcon(android.R.drawable.stat_sys_upload).setContentTitle("На компьютер: " + name).setOnlyAlertOnce(true).setOngoing(true);
                try {
                    HttpURLConnection h = (HttpURLConnection) new URL(b + "/api/upload?t=" + t + "&name=" + URLEncoder.encode(name, "UTF-8") + "&size=" + Math.max(0, size)).openConnection();
                    h.setRequestMethod("POST"); h.setDoOutput(true); h.setConnectTimeout(8000); h.setReadTimeout(120000);
                    h.setRequestProperty("X-Nebula-Device", URLEncoder.encode(Pc.device(), "UTF-8"));
                    if (size > 0) h.setFixedLengthStreamingMode(size); else h.setChunkedStreamingMode(65536);
                    try (InputStream in = getContentResolver().openInputStream(u); OutputStream o = h.getOutputStream()) {
                        byte[] buf = new byte[65536]; long sent = 0; int n; long last = 0;
                        while ((n = in.read(buf)) > 0) {
                            o.write(buf, 0, n); sent += n;
                            if (System.currentTimeMillis() - last > 500 && size > 0) { last = System.currentTimeMillis(); nb.setProgress(100, (int) (sent * 100 / size), false); nm.notify(5, nb.build()); }
                        }
                    }
                    if (h.getResponseCode() == 200) ok++;
                    h.disconnect();
                } catch (Exception e) { }
            }
            nm.cancel(5);
            final int done = ok;
            ui.post(() -> { Toast.makeText(this, done == list.size() ? "Отправлено на компьютер: " + done : "Отправлено " + done + " из " + list.size(), Toast.LENGTH_LONG).show(); web.reload(); });
        }).start();
    }

    void sendText(String text) {
        new Thread(() -> {
            String b = base != null ? base : Pc.find(this); if (b == null) return;
            try { Pc.post(b + "/api/clip?t=" + Pc.token(this), "text/plain; charset=utf-8", text.getBytes("UTF-8"), 8000); } catch (Exception ignored) { }
            ui.post(() -> Toast.makeText(this, "Текст скопирован на компьютере", Toast.LENGTH_SHORT).show());
        }).start();
    }

    boolean notifOn() {
        String flat = Settings.Secure.getString(getContentResolver(), "enabled_notification_listeners");
        return flat != null && flat.contains(new ComponentName(this, NotifService.class).flattenToString());
    }

    class Bridge {
        @JavascriptInterface public void copy(String s) { ui.post(() -> { ((ClipboardManager) getSystemService(Context.CLIPBOARD_SERVICE)).setPrimaryClip(ClipData.newPlainText("Остров", s)); }); }
        @JavascriptInterface public String paste() {
            try { ClipData c = ((ClipboardManager) getSystemService(Context.CLIPBOARD_SERVICE)).getPrimaryClip(); return c != null && c.getItemCount() > 0 ? String.valueOf(c.getItemAt(0).coerceToText(MainActivity.this)) : ""; }
            catch (Exception e) { return ""; }
        }
        @JavascriptInterface public void retry() { ui.post(MainActivity.this::connect); }
        @JavascriptInterface public void unpair() { Pc.prefs(MainActivity.this).edit().clear().apply(); ui.post(MainActivity.this::showWelcome); }
        @JavascriptInterface public void pair(String link) { ui.post(() -> { if (Pc.pair(MainActivity.this, link)) connect(); else Toast.makeText(MainActivity.this, "Это не ссылка острова", Toast.LENGTH_SHORT).show(); }); }
        @JavascriptInterface public boolean notifOn() { return MainActivity.this.notifOn(); }
        @JavascriptInterface public void notifSettings() { ui.post(() -> { try { startActivity(new Intent("android.settings.ACTION_NOTIFICATION_LISTENER_SETTINGS")); } catch (Exception e) { startActivity(new Intent(Settings.ACTION_SETTINGS)); } }); }
        @JavascriptInterface public String device() { return Pc.device(); }
    }
}
