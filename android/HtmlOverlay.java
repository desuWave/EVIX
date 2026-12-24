package org.evix.android;

import android.app.Activity;
import android.app.Dialog;
import android.graphics.Color;
import android.net.Uri;
import android.view.ViewGroup;
import android.webkit.ConsoleMessage;
import android.webkit.WebChromeClient;
import android.webkit.WebResourceRequest;
import android.webkit.WebResourceResponse;
import android.webkit.WebSettings;
import android.webkit.WebView;
import android.webkit.WebViewClient;

import java.io.ByteArrayInputStream;
import java.io.File;
import java.io.FileInputStream;
import java.util.Locale;

final class HtmlOverlay {

    private static final String HOST =
        "evix-html.invalid";

    private HtmlOverlay() {}

    static void open(Activity activity, String name)
        throws Exception {

        if (!SafImport.validName(name) ||
            !name.toLowerCase(Locale.ROOT).endsWith(".html"))
            throw new IllegalArgumentException(
                "Invalid HTML filename");

        File root = new File(
            activity.getFilesDir(),
            "home/imports").getCanonicalFile();

        File document = new File(root,name);

        if (!document.isFile() ||
            !document.getCanonicalFile()
                .getParentFile().equals(root))
            throw new IllegalArgumentException(
                "HTML document unavailable");

        Dialog overlay = new Dialog(
            activity,
            android.R.style.Theme_Black_NoTitleBar_Fullscreen);

        WebView view = new WebView(activity);

        view.setBackgroundColor(Color.BLACK);

        WebSettings settings = view.getSettings();

        settings.setJavaScriptEnabled(true);
        settings.setDomStorageEnabled(false);
        settings.setAllowFileAccess(false);
        settings.setAllowContentAccess(false);
        settings.setAllowFileAccessFromFileURLs(false);
        settings.setAllowUniversalAccessFromFileURLs(false);
        settings.setBlockNetworkLoads(true);
        settings.setJavaScriptCanOpenWindowsAutomatically(false);
        settings.setSupportMultipleWindows(false);

        view.setWebChromeClient(new WebChromeClient() {

            @Override
            public boolean onConsoleMessage(
                ConsoleMessage message) {

                android.util.Log.i(
                    "EVIX-HTML",
                    message.messageLevel() + ": " +
                    message.message());

                return true;
            }
        });

        view.setWebViewClient(new WebViewClient() {

            @Override
            public boolean shouldOverrideUrlLoading(
                WebView web,
                WebResourceRequest request) {

                return true;
            }

            @Override
            public WebResourceResponse shouldInterceptRequest(
                WebView web,
                WebResourceRequest request) {

                try {

                    Uri uri = request.getUrl();

                    if (!"https".equals(uri.getScheme()) ||
                        !HOST.equals(uri.getHost()) ||
                        !"GET".equals(request.getMethod()))
                        return blocked();

                    String fileName = uri.getLastPathSegment();

                    if (!SafImport.validName(fileName) ||
                        uri.getPathSegments().size() != 1)
                        return blocked();

                    String lower =
                        fileName.toLowerCase(Locale.ROOT);

                    boolean allowed =
                        fileName.equals(name) ||
                        fileName.equals("runtime.js") ||
                        fileName.equals("world.json") ||
                        fileName.equals("three.module.js") ||
                        fileName.equals("three.core.js") ||
                        lower.equals("license");

                    if (!allowed)
                        return blocked();

                    File file = new File(root,fileName);

                    if (!file.isFile() ||
                        !file.getCanonicalFile()
                            .getParentFile().equals(root) ||
                        file.length() > 67108864L)
                        return blocked();

                    String mime =
                        lower.endsWith(".html") ?
                            "text/html" :
                        lower.endsWith(".js") ?
                            "text/javascript" :
                        lower.endsWith(".json") ?
                            "application/json" :
                            "text/plain";

                    return new WebResourceResponse(
                        mime,
                        "UTF-8",
                        new FileInputStream(file));

                } catch (Exception error) {

                    return blocked();
                }
            }
        });

        overlay.setContentView(
            view,
            new ViewGroup.LayoutParams(
                ViewGroup.LayoutParams.MATCH_PARENT,
                ViewGroup.LayoutParams.MATCH_PARENT));

        overlay.setOnDismissListener(dialog -> {

            view.stopLoading();
            view.destroy();
        });

        overlay.show();

        view.loadUrl(
            "https://" + HOST + "/" +
            Uri.encode(name));
    }

    private static WebResourceResponse blocked() {

        return new WebResourceResponse(
            "text/plain",
            "UTF-8",
            new ByteArrayInputStream(new byte[0]));
    }
}
