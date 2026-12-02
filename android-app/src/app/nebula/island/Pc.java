package app.nebula.island;

import android.content.Context;
import android.content.SharedPreferences;
import android.net.Uri;
import android.net.wifi.WifiManager;
import android.os.Build;
import java.io.ByteArrayOutputStream;
import java.io.InputStream;
import java.io.OutputStream;
import java.net.DatagramPacket;
import java.net.DatagramSocket;
import java.net.HttpURLConnection;
import java.net.InetAddress;
import java.net.URL;
import java.net.URLEncoder;
import java.security.MessageDigest;

/** Pairing data and finding the computer. */
public class Pc {
    public static SharedPreferences prefs(Context c) { return c.getSharedPreferences("pc", Context.MODE_PRIVATE); }
    public static String token(Context c) { return prefs(c).getString("token", null); }
    public static String base(Context c) { return prefs(c).getString("base", null); }
    public static String remote(Context c) { return prefs(c).getString("remote", null); }

    /** Saves a link like http://192.168.0.5:47800/?t=abc or https://x.trycloudflare.com/?t=abc */
    public static boolean pair(Context c, String link) {
        try {
            Uri u = Uri.parse(link.trim());
            if ("nebula".equals(u.getScheme())) { String inner = u.getQueryParameter("u"); if (inner == null) return false; u = Uri.parse(inner); }
            String t = u.getQueryParameter("t");
            if (t == null || u.getHost() == null) return false;
            String b = u.getScheme() + "://" + u.getHost() + (u.getPort() > 0 ? ":" + u.getPort() : "");
            SharedPreferences.Editor e = prefs(c).edit().putString("token", t);
            if ("https".equals(u.getScheme())) e.putString("remote", b); else e.putString("base", b);
            e.apply();
            return true;
        } catch (Exception e) { return false; }
    }

    static String hash8(String token) {
        try {
            byte[] h = MessageDigest.getInstance("SHA-1").digest(token.getBytes("UTF-8"));
            StringBuilder sb = new StringBuilder(); for (int i = 0; i < 4; i++) sb.append(String.format("%02x", h[i])); return sb.toString();
        } catch (Exception e) { return ""; }
    }

    static boolean alive(String base, String token, int timeout) {
        if (base == null) return false;
        try {
            HttpURLConnection h = (HttpURLConnection) new URL(base + "/api/ping?t=" + token).openConnection();
            h.setConnectTimeout(timeout); h.setReadTimeout(timeout);
            int code = h.getResponseCode(); h.disconnect();
            return code == 200;
        } catch (Exception e) { return false; }
    }

    /** Finds the computer: last address, then a broadcast in the Wi-Fi, then the internet link. Returns base url or null. */
    public static String find(Context c) {
        String t = token(c); if (t == null) return null;
        String b = base(c);
        if (alive(b, t, 1500)) return b;
        String found = broadcast(c, t);
        if (found != null) { prefs(c).edit().putString("base", found).apply(); return found; }
        String r = remote(c);
        if (alive(r, t, 5000)) return r;
        return null;
    }

    static String broadcast(Context c, String token) {
        WifiManager.MulticastLock lock = null;
        try {
            WifiManager wm = (WifiManager) c.getApplicationContext().getSystemService(Context.WIFI_SERVICE);
            lock = wm.createMulticastLock("nebula"); lock.acquire();
        } catch (Exception ignored) { }
        try (DatagramSocket s = new DatagramSocket()) {
            s.setBroadcast(true); s.setSoTimeout(700);
            byte[] q = "NEBULA?".getBytes("UTF-8");
            String want = hash8(token);
            for (int attempt = 0; attempt < 3; attempt++) {
                s.send(new DatagramPacket(q, q.length, InetAddress.getByName("255.255.255.255"), 47799));
                long end = System.currentTimeMillis() + 900;
                while (System.currentTimeMillis() < end) {
                    try {
                        byte[] buf = new byte[256]; DatagramPacket p = new DatagramPacket(buf, buf.length); s.receive(p);
                        String[] parts = new String(p.getData(), 0, p.getLength(), "UTF-8").split("\\|");
                        if (parts.length >= 3 && parts[0].equals("NEBULA") && parts[2].equals(want)) {
                            String b = "http://" + p.getAddress().getHostAddress() + ":" + parts[1];
                            if (alive(b, token, 1500)) return b;
                        }
                    } catch (java.net.SocketTimeoutException te) { break; }
                }
            }
        } catch (Exception ignored) { }
        finally { try { if (lock != null) lock.release(); } catch (Exception ignored) { } }
        return null;
    }

    public static String device() { return Build.MANUFACTURER.substring(0, 1).toUpperCase() + Build.MANUFACTURER.substring(1) + " " + Build.MODEL; }

    public static String post(String url, String contentType, byte[] body, int timeout) {
        try {
            HttpURLConnection h = (HttpURLConnection) new URL(url).openConnection();
            h.setConnectTimeout(timeout); h.setReadTimeout(timeout); h.setRequestMethod("POST"); h.setDoOutput(true);
            h.setRequestProperty("Content-Type", contentType);
            h.setRequestProperty("X-Nebula-Device", URLEncoder.encode(device(), "UTF-8"));
            h.setFixedLengthStreamingMode(body.length);
            try (OutputStream o = h.getOutputStream()) { o.write(body); }
            return read(h);
        } catch (Exception e) { return null; }
    }
    public static String get(String url, int timeout) {
        try {
            HttpURLConnection h = (HttpURLConnection) new URL(url).openConnection();
            h.setConnectTimeout(timeout); h.setReadTimeout(timeout);
            h.setRequestProperty("X-Nebula-Device", URLEncoder.encode(device(), "UTF-8"));
            return read(h);
        } catch (Exception e) { return null; }
    }
    static String read(HttpURLConnection h) throws Exception {
        if (h.getResponseCode() != 200) { h.disconnect(); return null; }
        try (InputStream in = h.getInputStream()) {
            ByteArrayOutputStream b = new ByteArrayOutputStream(); byte[] buf = new byte[8192]; int n;
            while ((n = in.read(buf)) > 0) b.write(buf, 0, n);
            return b.toString("UTF-8");
        } finally { h.disconnect(); }
    }
}
