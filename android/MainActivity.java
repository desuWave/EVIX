package org.evix.android;

import android.app.Activity;
import android.os.Bundle;
import android.os.Build;
import android.graphics.Color;
import android.graphics.Typeface;
import android.view.View;
import android.view.Gravity;
import android.view.WindowInsets;
import android.widget.*;
import android.text.InputType;
import android.content.ClipData;
import android.content.ClipboardManager;
import android.content.Context;

import java.io.*;
import java.security.MessageDigest;
import java.nio.charset.StandardCharsets;
import java.util.Arrays;

public final class MainActivity extends Activity {
    private TextView output;
    private EditText input;
    private ScrollView scroll;

    private final StringBuilder history =
        new StringBuilder();

    private boolean busy;

    private boolean safPickerPending;

    private ClipboardBridge clipboardBridge;

    private LinearLayout controls;
    private LinearLayout actionButtons;

    private boolean atlEnabled = true;
    private boolean imeVisible;
    private int atlWidth = 48;
    private String atlButtons = "auto";

    private int appliedLayout = -1;
    private int appliedWidth = -1;

    private static final String[] DISPLAY_MODES = {
        "normal", "status", "navigation", "full"
    };

    private int displayMode;

    private static final int GREEN =
        Color.rgb(134, 239, 172);

    @Override
    public void onCreate(Bundle state) {
        super.onCreate(state);

        try {

            clipboardBridge =
                new ClipboardBridge(this);

            RuntimeProcess.setClipboardEndpoint(
                clipboardBridge.endpoint());

            new Thread(
                clipboardBridge,
                "EVIX-clipboard").start();

        }
        catch (Exception ex) {

            RuntimeProcess.setClipboardEndpoint(null);

            if (clipboardBridge != null)
                clipboardBridge.close();

            clipboardBridge = null;

            android.util.Log.w(
                "EVIX-ECP",
                "Clipboard initialization failed", ex);
        }

        if (Build.VERSION.SDK_INT >= 30)
            getWindow().setDecorFitsSystemWindows(false);

        atlButtons = getPreferences(MODE_PRIVATE)
            .getString("atl_buttons", "auto");

        if (!validButtonMode(atlButtons))
            atlButtons = "auto";

        atlEnabled = getPreferences(MODE_PRIVATE)
            .getBoolean("atl_enabled", true);

        atlWidth = getPreferences(MODE_PRIVATE)
            .getInt("atl_width", 48);

        if (atlWidth < 30 || atlWidth > 70)
            atlWidth = 48;

        LinearLayout root = new LinearLayout(this);
        root.setOrientation(LinearLayout.VERTICAL);
        root.setBackgroundColor(Color.rgb(16, 18, 20));

        int pad = dp(12);
        root.setPadding(pad, pad, pad, pad);

        root.setOnApplyWindowInsetsListener((view, insets) -> {

            if (Build.VERSION.SDK_INT >= 30) {

                android.graphics.Insets safe =
                    insets.getInsets(
                        WindowInsets.Type.systemBars() |
                        WindowInsets.Type.displayCutout() |
                        WindowInsets.Type.ime());

                view.setPadding(
                    pad + safe.left,
                    pad + safe.top,
                    pad + safe.right,
                    pad + safe.bottom);

                imeVisible =
                    insets.isVisible(WindowInsets.Type.ime());

            } else {

                view.setPadding(
                    pad + insets.getSystemWindowInsetLeft(),
                    pad + insets.getSystemWindowInsetTop(),
                    pad + insets.getSystemWindowInsetRight(),
                    pad + insets.getSystemWindowInsetBottom());

                imeVisible =
                    insets.getSystemWindowInsetBottom() -
                    insets.getStableInsetBottom() > dp(80);
            }

            applyAtl();

            return insets;
        });

        TextView title = new TextView(this);
        title.setText("EVIX");
        title.setTextColor(Color.WHITE);
        title.setTextSize(25);
        title.setTypeface(Typeface.MONOSPACE);
        root.addView(title);

        TextView subtitle = new TextView(this);
        subtitle.setText("Micro System | Android Host 007F9");
        subtitle.setTextColor(Color.LTGRAY);
        subtitle.setTextSize(12);
        root.addView(subtitle);

        scroll = new ScrollView(this);
        scroll.setFillViewport(true);

        output = new TextView(this);
        output.setTypeface(Typeface.MONOSPACE);
        output.setTextColor(GREEN);
        output.setTextSize(12);
        output.setTextIsSelectable(true);
        output.setGravity(Gravity.TOP);

        scroll.addView(output);

        root.addView(scroll,
            new LinearLayout.LayoutParams(-1, 0, 1));

        input = new EditText(this);
        input.setSingleLine(true);
        input.setTypeface(Typeface.MONOSPACE);
        input.setTextColor(GREEN);
        input.setHintTextColor(Color.GRAY);
        input.setHint("EVIX $");

        input.setInputType(
            InputType.TYPE_CLASS_TEXT |
            InputType.TYPE_TEXT_FLAG_NO_SUGGESTIONS);

        input.setImeOptions(
            android.view.inputmethod.EditorInfo.IME_ACTION_GO |
            android.view.inputmethod.EditorInfo.IME_FLAG_NO_EXTRACT_UI);

        controls = new LinearLayout(this);

        controls.addView(input,
            new LinearLayout.LayoutParams(-1, -2));

        actionButtons = new LinearLayout(this);
        actionButtons.setOrientation(LinearLayout.HORIZONTAL);

        LinearLayout buttons = actionButtons;

        addButton(buttons, "RUN", this::executeInput);

        addButton(buttons, "EIM", () -> {
            setDisplayMode(
                (displayMode + 1) %
                    DISPLAY_MODES.length);
        });

        addButton(buttons, "COPY", () -> {
            ClipboardManager clipboard =
                (ClipboardManager)getSystemService(
                    Context.CLIPBOARD_SERVICE);

            clipboard.setPrimaryClip(
                ClipData.newPlainText(
                    "EVIX", history.toString()));

            Toast.makeText(this, "Copied",
                Toast.LENGTH_SHORT).show();
        });

        addButton(buttons, "CLEAR", () -> {
            history.setLength(0);
            output.setText("");
        });

        controls.addView(actionButtons,
            new LinearLayout.LayoutParams(-1, -2));

        root.addView(controls,
            new LinearLayout.LayoutParams(-1, -2));

        input.setOnEditorActionListener((v, id, event) -> {
            executeInput();
            return true;
        });

        setContentView(root);
        applyAtl();

        root.post(() -> {
            root.requestApplyInsets();
            applyAtl();
        });

        displayMode = getPreferences(MODE_PRIVATE)
            .getInt("display_mode", 0);

        if (displayMode < 0 ||
            displayMode >= DISPLAY_MODES.length)
            displayMode = 0;

        root.post(this::applyDisplayMode);

        append("EVIX.Android 0.2.28");
        append("HOST=READY");
        append("HOST_BUILD=007F9");
        append("HOST_VERSION=0.2.28-host.9");
        append("ANDROID_API=" + Build.VERSION.SDK_INT);
        append("ABI=" + Build.SUPPORTED_ABIS[0]);
        append("RUNTIME=CORE_SESSION_AVAILABLE");
        append("EV_APT=EMBEDDED");
        append("EV_APT_RUNTIME=PROCESS_AVAILABLE");
        append("Type help for available commands.");

        runTask(this::verifyCore);
    }

    private void addButton(
        LinearLayout row, String label, Runnable action) {

        Button button = new Button(this);
        button.setText(label);
        button.setMinWidth(0);
        button.setMinimumWidth(0);
        button.setMinHeight(0);
        button.setMinimumHeight(0);

        button.setPadding(dp(3), 0, dp(3), 0);

        button.setMaxLines(1);
        button.setHorizontallyScrolling(false);
        button.setGravity(Gravity.CENTER);

        button.setEllipsize(
            android.text.TextUtils.TruncateAt.END);

        button.setAutoSizeTextTypeUniformWithConfiguration(
            8, 14, 1,
            android.util.TypedValue.COMPLEX_UNIT_SP);
        button.setOnClickListener(v -> action.run());

        row.addView(button,
            new LinearLayout.LayoutParams(0, dp(48), 1));
    }

    private void setDisplayMode(int mode) {
        displayMode = mode;

        getPreferences(MODE_PRIVATE)
            .edit()
            .putInt("display_mode", mode)
            .apply();

        applyDisplayMode();

        append("EIM=" + DISPLAY_MODES[mode]);
    }

    private void applyDisplayMode() {
        boolean hideStatus =
            displayMode == 1 || displayMode == 3;

        boolean hideNavigation =
            displayMode == 2 || displayMode == 3;

        if (Build.VERSION.SDK_INT >= 30) {
            android.view.WindowInsetsController controller =
                getWindow().getInsetsController();

            if (controller == null)
                return;

            controller.setSystemBarsBehavior(
                android.view.WindowInsetsController
                    .BEHAVIOR_SHOW_TRANSIENT_BARS_BY_SWIPE);

            int status =
                WindowInsets.Type.statusBars();

            int navigation =
                WindowInsets.Type.navigationBars();

            if (hideStatus)
                controller.hide(status);
            else
                controller.show(status);

            if (hideNavigation)
                controller.hide(navigation);
            else
                controller.show(navigation);

        } else {
            int flags = 0;

            if (hideStatus)
                flags |= View.SYSTEM_UI_FLAG_FULLSCREEN;

            if (hideNavigation)
                flags |= View.SYSTEM_UI_FLAG_HIDE_NAVIGATION;

            if (hideStatus || hideNavigation)
                flags |= View.SYSTEM_UI_FLAG_IMMERSIVE_STICKY;

            getWindow().getDecorView()
                .setSystemUiVisibility(flags);
        }

        getWindow().getDecorView()
            .requestApplyInsets();
    }

    @Override
    public void onWindowFocusChanged(boolean focused) {
        super.onWindowFocusChanged(focused);

        if (focused)
            applyDisplayMode();
    }

    @Override
    protected void onStart() {
        super.onStart();
        VisionService.activityVisible = true;
    }

    @Override
    protected void onStop() {

        closePresentation();
        VisionService.activityVisible = false;
        super.onStop();
    }

    @Override
    protected void onActivityResult(
        int request, int result,
        android.content.Intent data) {

        super.onActivityResult(request, result, data);

        if (request == SafImport.REQUEST) {
            handleSafResult(result, data);
            return;
        }

        if (request != 989)
            return;

        if (result != RESULT_OK || data == null) {
            append("EV_CONSENT_DENIED");
            return;
        }

        try {
            android.content.Intent service =
                new android.content.Intent(
                    this, VisionService.class);

            service.putExtra("result", result);
            service.putExtra("data", data);

            startForegroundService(service);
            append("EV_START_REQUEST_ACCEPTED");

        } catch (Exception ex) {
            append("EV_SERVICE_ERROR=" + ex);
        }
    }

    private boolean cameraPermitted() {
        return checkSelfPermission(
            android.Manifest.permission.CAMERA) ==
            android.content.pm.PackageManager.PERMISSION_GRANTED;
    }

    private void inspectCameras() {
        try {
            android.hardware.camera2.CameraManager manager =
                getSystemService(
                    android.hardware.camera2.CameraManager.class);

            String[] ids = manager.getCameraIdList();

            append("EV_CAMERA_COUNT=" + ids.length);
            append("EV_CAMERA_PERMISSION=" +
                (cameraPermitted() ? "GRANTED" : "NOT_GRANTED"));

            for (String id : ids) {
                android.hardware.camera2.CameraCharacteristics c =
                    manager.getCameraCharacteristics(id);

                Integer facing = c.get(
                    android.hardware.camera2
                        .CameraCharacteristics.LENS_FACING);

                String direction = "UNKNOWN";

                if (facing != null) {
                    switch (facing) {
                        case 0:
                            direction = "FRONT";
                            break;
                        case 1:
                            direction = "BACK";
                            break;
                        case 2:
                            direction = "EXTERNAL";
                            break;
                    }
                }

                append("CAMERA_ID=" + id);
                append("CAMERA_FACING=" + direction);

                append("SENSOR_ORIENTATION=" + c.get(
                    android.hardware.camera2
                        .CameraCharacteristics.SENSOR_ORIENTATION));

                append("HARDWARE_LEVEL=" + c.get(
                    android.hardware.camera2
                        .CameraCharacteristics
                        .INFO_SUPPORTED_HARDWARE_LEVEL));

                android.hardware.camera2.params.StreamConfigurationMap map =
                    c.get(android.hardware.camera2
                        .CameraCharacteristics
                        .SCALER_STREAM_CONFIGURATION_MAP);

                if (map != null) {
                    android.util.Size[] sizes =
                        map.getOutputSizes(
                            android.graphics.ImageFormat.YUV_420_888);

                    if (sizes != null) {
                        StringBuilder text =
                            new StringBuilder("YUV_SIZES=");

                        for (android.util.Size size : sizes) {
                            if (text.length() > 10)
                                text.append(",");

                            text.append(size.getWidth())
                                .append("x")
                                .append(size.getHeight());
                        }

                        append(text.toString());
                    }
                }
            }

            append("EV_CAMERA_DISCOVERY=PASS");

        } catch (Exception ex) {
            append("EV_CAMERA_ERROR=" + ex);
        }
    }

    @Override
    public void onRequestPermissionsResult(
        int request,
        String[] permissions,
        int[] results) {

        super.onRequestPermissionsResult(
            request, permissions, results);

        if (request == 991) {
            append("EV_CAMERA_PERMISSION=" +
                (cameraPermitted() ? "GRANTED" : "DENIED"));
        }
    }

    private void startCameraSensor(String command) {

        if (CameraService.active()) {
            append("EV_CAMERA_ALREADY_ACTIVE");
            append("Use ev camera stop before restarting");
            return;
        }

        if (!cameraPermitted()) {
            append("EV_CAMERA_PERMISSION_REQUIRED");
            append("Use ev camera permit");
            return;
        }

        if (!VisionService.activityVisible) {
            append("EV_CAMERA_VISIBLE_ACTIVITY_REQUIRED");
            return;
        }

        try {
            String[] parts = command.trim().split("\\s+");

            if (parts.length != 4 &&
                parts.length != 7) {

                append("Usage: ev camera start ID [WIDTH HEIGHT FPS]");
                return;
            }

            String id = parts[3];

            int width = parts.length == 7 ?
                Integer.parseInt(parts[4]) : 320;

            int height = parts.length == 7 ?
                Integer.parseInt(parts[5]) : 240;

            int fps = parts.length == 7 ?
                Integer.parseInt(parts[6]) : 5;

            android.content.Intent service =
                new android.content.Intent(
                    this, CameraService.class);

            service.putExtra("camera", id);
            service.putExtra("width", width);
            service.putExtra("height", height);
            service.putExtra("fps", fps);

            startForegroundService(service);

            append("EV_CAMERA_START_REQUESTED");

        } catch (Exception ex) {
            append("EV_CAMERA_START_ERROR=" + ex);
        }
    }

    private void exitEvix() {

        append("EVIX_SHUTDOWN=REQUESTED");

        try {
            stopService(new android.content.Intent(
                this, VisionService.class));

            stopService(new android.content.Intent(
                this, CameraService.class));

            getWindow().clearFlags(
                android.view.WindowManager.LayoutParams
                    .FLAG_KEEP_SCREEN_ON);

            android.view.inputmethod.InputMethodManager ime =
                getSystemService(
                    android.view.inputmethod.InputMethodManager.class);

            android.view.View focus = getCurrentFocus();

            if (ime != null && focus != null) {
                ime.hideSoftInputFromWindow(
                    focus.getWindowToken(), 0);
            }

            append("EV_SENSOR_STOP_REQUESTS=ISSUED");

            finishAndRemoveTask();

        } catch (Exception ex) {
            append("EVIX_SHUTDOWN_ERROR=" + ex);
        }
    }

    private void manualPage(
        String name,
        String synopsis,
        String description,
        String parameters,
        String examples) {

        append("");
        append("EVIX MANUAL — " + name);
        append("==============================");

        append("NAME");
        append("    " + name);

        append("SYNOPSIS");
        append("    " + synopsis);

        append("DESCRIPTION");
        append("    " + description);

        append("PARAMETERS");
        append("    " + parameters);

        append("EXAMPLES");
        append("    " + examples);

        append("==============================");
    }

    private void showManual(String topic) {

        switch (topic.toLowerCase(java.util.Locale.ROOT)) {

            case "":
            case "document":
            case "index":
            case "man":

                append("EVIX MANUAL INDEX");
                append("SYSTEM:");
                append("  apk status");
                append("  help version host verify");
                append("  storage selftest uname id pwd");
                append("  import | import list | import verify | import help");
                append("  clear exit man");
                append("DISPLAY:");
                append("  eim normal status navigation full");
                append("  atl on off reset width");
                append("  atl buttons");
                append("  copy");
                append("VISION:");
                append("  ev start status stop");
                append("  ev camera list permit");
                append("  ev camera start status stop");
                append("Usage: man COMMAND");
                append("Example: man ev camera start");
                append("Runtime commands are not connected.");
                return;

            case "apk":
            case "apk status":

                manualPage(
                    "APK(1)",
                    "apk [status]",
                    "EV.APT Android Package Toolkit. " +
                    "Managed components are embedded in EVIX.",
                    "APK inspection, update preflight, " +
                    "installation authorization, session management " +
                    "and installation status are supported. " +
                    "Application removal is not provided.",
                    "apk info\n" +
                    "    apk permit\n" +
                    "    apk permit request\n" +
                    "    apk preflight FILE\n" +
                    "    apk install FILE\n" +
                    "    apk install-status\n" +
                    "    apk sessions\n" +
                    "    apk cancel ID");
                return;

            case "import":
            case "import list":
            case "import verify":
            case "import help":

                append(SafImport.help());
                return;

            case "help":

                manualPage(
                    "HELP(1)",
                    "help",
                    "List available Android host commands.",
                    "None.",
                    "help; man index");
                return;

            case "version":

                manualPage(
                    "VERSION(1)",
                    "version",
                    "Display EVIX version information.",
                    "None.",
                    "version");
                return;

            case "host":

                manualPage(
                    "HOST(1)",
                    "host",
                    "Display Android host diagnostics.",
                    "None.",
                    "host");
                return;

            case "verify":

                manualPage(
                    "VERIFY(1)",
                    "verify",
                    "Verify embedded EVIX core and native assets.",
                    "None.",
                    "verify");
                return;

            case "storage":

                manualPage(
                    "STORAGE(1)",
                    "storage",
                    "Display private application storage and free bytes.",
                    "None.",
                    "storage");
                return;

            case "selftest":

                manualPage(
                    "SELFTEST(1)",
                    "selftest",
                    "Run the Android host private-storage test.",
                    "None.",
                    "selftest");
                return;

            case "uname":

                manualPage(
                    "UNAME(1)",
                    "uname",
                    "Display Android Linux kernel information.",
                    "None. Executes system uname -a.",
                    "uname");
                return;

            case "id":

                manualPage(
                    "ID(1)",
                    "id",
                    "Display application UID, GID and security context.",
                    "None.",
                    "id");
                return;

            case "pwd":

                manualPage(
                    "PWD(1)",
                    "pwd",
                    "Display the host working directory.",
                    "None.",
                    "pwd");
                return;

            case "copy":

                manualPage(
                    "COPY(1)",
                    "copy",
                    "Copy terminal history to the Android clipboard.",
                    "None.",
                    "copy");
                return;

            case "clear":

                manualPage(
                    "CLEAR(1)",
                    "clear",
                    "Clear visible terminal output.",
                    "None.",
                    "clear");
                return;

            case "exit":

                manualPage(
                    "EXIT(1)",
                    "exit",
                    "Request sensor shutdown and close the EVIX task.",
                    "None. Does not forcibly kill the Android process.",
                    "ev stop; ev camera stop; exit");
                return;

            case "atl":
            case "atl on":
            case "atl off":
            case "atl width":
            case "atl buttons":
            case "atl buttons auto":
            case "atl buttons hide":
            case "atl buttons portrait":
            case "atl buttons landscape":
            case "atl buttons show":
            case "atl reset":

                manualPage(
                    "ATL(1)",
                    "atl [on|off|reset|width PERCENT]\n" +
                    "    atl buttons MODE",
                    "Adaptive terminal layout. Automatically hides " +
                    "buttons when the software keyboard is visible.",
                    "Default width=48 percent. Range=30..70. " +
                    "Settings persist between launches. " +
                    "Buttons: auto=IME-aware; hide=always hidden; " +
                    "portrait=hide in portrait; landscape=hide in landscape; " +
                    "Both orientation modes also hide buttons with IME. " +
                    "show=always visible. ATL off overrides policy.",
                    "atl on\n" +
                    "    atl width 48\n" +
                    "    atl off\n" +
                    "    atl reset");
                return;

            case "eim":
            case "eim normal":
            case "eim status":
            case "eim navigation":
            case "eim full":

                manualPage(
                    "EIM(1)",
                    "eim [normal|status|navigation|full]",
                    "Control Android system bar visibility. Settings persist.",
                    "normal=show both; status=hide status bar; " +
                    "navigation=hide navigation bar; full=hide both.",
                    "eim full; eim normal");
                return;

            case "ev":

                manualPage(
                    "EV(1)",
                    "ev start | ev status | ev stop",
                    "EVI Vision screen sensor. Uses Android MediaProjection.",
                    "Screen capture requires explicit system consent.",
                    "ev start; ev status; ev stop");
                return;

            case "ev start":

                manualPage(
                    "EV-START(1)",
                    "ev start",
                    "Request consent and start the screen sensor.",
                    "None. Each new capture session needs consent.",
                    "ev start");
                return;

            case "ev status":

                manualPage(
                    "EV-STATUS(1)",
                    "ev status",
                    "Display screen sensor state, frame counters and errors.",
                    "None.",
                    "ev status");
                return;

            case "ev stop":

                manualPage(
                    "EV-STOP(1)",
                    "ev stop",
                    "Request screen capture shutdown.",
                    "None.",
                    "ev stop");
                return;

            case "ev camera":

                manualPage(
                    "EV-CAMERA(1)",
                    "ev camera",
                    "Physical Camera2 sensor and permission interface.",
                    "See list, permit, start, status and stop.",
                    "man ev camera start");
                return;

            case "ev camera list":

                manualPage(
                    "EV-CAMERA-LIST(1)",
                    "ev camera list",
                    "List camera IDs, orientations, hardware levels " +
                    "and supported YUV resolutions.",
                    "None. Does not activate the sensor.",
                    "ev camera list");
                return;

            case "ev camera permit":

                manualPage(
                    "EV-CAMERA-PERMIT(1)",
                    "ev camera permit",
                    "Request Android CAMERA permission.",
                    "None. User authorization required.",
                    "ev camera permit");
                return;

            case "ev camera start":

                manualPage(
                    "EV-CAMERA-START(1)",
                    "ev camera start ID [W H FPS]",
                    "Start one physical camera in a foreground service.",
                    "ID=camera identifier; W/H=supported YUV size; " +
                    "FPS=1..30 sample limit. Defaults: 320x240, 5 FPS. " +
                    "Requires CAMERA permission and visible Activity.",
                    "ev camera start 0\n" +
                    "    ev camera start 1 640 480 5");
                return;

            case "ev camera status":

                manualPage(
                    "EV-CAMERA-STATUS(1)",
                    "ev camera status",
                    "Display camera state, frame counters, resolution, " +
                    "sample limit, orientation and errors.",
                    "None.",
                    "ev camera status");
                return;

            case "ev camera stop":

                manualPage(
                    "EV-CAMERA-STOP(1)",
                    "ev camera stop",
                    "Request camera shutdown and resource release.",
                    "None.",
                    "ev camera stop");
                return;

            default:

                append("MAN_PAGE_NOT_FOUND=" + topic);
                append("Use man or man index.");
        }
    }

    private boolean landscape() {
        return getResources().getConfiguration().orientation ==
            android.content.res.Configuration.ORIENTATION_LANDSCAPE;
    }

    private void applyAtl() {

        if (controls == null || actionButtons == null)
            return;

        boolean hidden = shouldHideButtons();
        boolean horizontal =
            atlEnabled && landscape() && !hidden;

        int mode = (horizontal ? 1 : 0) |
                   (hidden ? 2 : 0);

        if (appliedLayout == mode &&
            appliedWidth == atlWidth)
            return;

        appliedLayout = mode;
        appliedWidth = atlWidth;

        controls.setOrientation(
            horizontal ?
                LinearLayout.HORIZONTAL :
                LinearLayout.VERTICAL);

        actionButtons.setVisibility(
            hidden ? View.GONE : View.VISIBLE);

        if (horizontal) {

            controls.setGravity(Gravity.CENTER_VERTICAL);
            controls.setWeightSum(100);

            input.setLayoutParams(
                new LinearLayout.LayoutParams(
                    0, -2, atlWidth));

            actionButtons.setLayoutParams(
                new LinearLayout.LayoutParams(
                    0, -2, 100 - atlWidth));

        } else {

            controls.setWeightSum(0);

            input.setLayoutParams(
                new LinearLayout.LayoutParams(-1, -2));

            actionButtons.setLayoutParams(
                new LinearLayout.LayoutParams(-1, -2));
        }

        controls.requestLayout();
    }

    private boolean validButtonMode(String mode) {

        return "auto".equals(mode) ||
               "hide".equals(mode) ||
               "portrait".equals(mode) ||
               "landscape".equals(mode) ||
               "show".equals(mode);
    }

    private boolean shouldHideButtons() {

        if (!atlEnabled)
            return false;

        switch (atlButtons) {

            case "hide":
                return true;

            case "portrait":
                return !landscape() || imeVisible;

            case "landscape":
                return landscape() || imeVisible;

            case "show":
                return false;

            default:
                return imeVisible;
        }
    }

    private void copyTerminal() {

        ClipboardManager clipboard =
            (ClipboardManager)getSystemService(
                Context.CLIPBOARD_SERVICE);

        clipboard.setPrimaryClip(
            ClipData.newPlainText(
                "EVIX", history.toString()));

        Toast.makeText(this, "Copied",
            Toast.LENGTH_SHORT).show();
    }

    private void atlStatus() {
        append("ATL_BUTTON_MODE=" + atlButtons);

        append("ATL=" +
            (atlEnabled ? "ON" : "OFF"));

        append("ATL_WIDTH=" + atlWidth);

        append("ATL_IME_VISIBLE=" + imeVisible);

        append("ATL_ORIENTATION=" +
            (landscape() ? "LANDSCAPE" : "PORTRAIT"));

        append("ATL_BUTTONS=" +
            (actionButtons.getVisibility() == View.VISIBLE ?
                "VISIBLE" : "HIDDEN"));

        append("ATL_INPUT_WIDTH_PX=" + input.getWidth());
        append("ATL_CONTROLS_WIDTH_PX=" + controls.getWidth());
    }

    private void atlCommand(String command) {

        if (command.equals("atl buttons")) {
            append("ATL_BUTTON_MODE=" + atlButtons);
            append("auto|hide|portrait|landscape|show");
            return;
        }

        if (command.startsWith("atl buttons ")) {

            String mode = command.substring(12).trim();

            if (!validButtonMode(mode)) {
                append("ATL_INVALID_BUTTON_MODE");
                append("auto|hide|portrait|landscape|show");
                return;
            }

            atlButtons = mode;

            getPreferences(MODE_PRIVATE)
                .edit()
                .putString("atl_buttons", atlButtons)
                .apply();

            applyAtl();
            controls.post(this::atlStatus);
            return;
        }

        if (command.equals("atl")) {
            atlStatus();
            return;
        }

        if (command.equals("atl on")) {
            atlEnabled = true;

        } else if (command.equals("atl off")) {
            atlEnabled = false;

        } else if (command.equals("atl reset")) {
            atlButtons = "auto";
            atlEnabled = true;
            atlWidth = 48;

        } else if (command.startsWith("atl width ")) {

            try {
                int width = Integer.parseInt(
                    command.substring(10).trim());

                if (width < 30 || width > 70) {
                    append("ATL_WIDTH_RANGE=30..70");
                    return;
                }

                atlWidth = width;

            } catch (NumberFormatException ex) {
                append("ATL_INVALID_WIDTH");
                return;
            }

        } else {

            append("Usage: atl [on|off|reset|width PERCENT]");
            return;
        }

        getPreferences(MODE_PRIVATE)
            .edit()
            .putBoolean("atl_enabled", atlEnabled)
            .putInt("atl_width", atlWidth)
            .putString("atl_buttons", atlButtons)
            .apply();

        applyAtl();

        controls.post(this::atlStatus);
    }

    @Override
    public void onConfigurationChanged(
        android.content.res.Configuration config) {

        super.onConfigurationChanged(config);

        appliedLayout = -1;

        applyAtl();

        getWindow().getDecorView().requestApplyInsets();
    }

    private int dp(int value) {
        return Math.round(value *
            getResources().getDisplayMetrics().density);
    }

    private void append(String text) {
        history.append(text).append('\n');

        if (history.length() > 32768)
            history.delete(0, history.length() - 32768);

        output.setText(history.toString());

        scroll.post(() ->
            scroll.fullScroll(View.FOCUS_DOWN));
    }

    private android.app.Dialog presentationDialog;

    private static final class PresentationFrames {

        final int width;
        final int height;
        final byte[][] frames;

        // Explicit constructor avoids the Java 8
        // synthetic private-constructor marker.
        PresentationFrames(
            int width, int height, int count)
        {
            this.width = width;
            this.height = height;
            this.frames = new byte[count][];
        }
    }

    private static int rgbaToArgb(
        byte[] rgba, int offset)
    {
        return
            ((rgba[offset + 3] & 255) << 24) |
            ((rgba[offset] & 255) << 16) |
            ((rgba[offset + 1] & 255) << 8) |
             (rgba[offset + 2] & 255);
    }

    private static boolean presentationSelftest() {

        byte[] pixels = {
            (byte)255, 0, 0, (byte)255,
            0, (byte)255, 0, (byte)128,
            0, 0, (byte)255, 64
        };

        return
            rgbaToArgb(pixels, 0) == 0xFFFF0000 &&
            rgbaToArgb(pixels, 4) == 0x8000FF00 &&
            rgbaToArgb(pixels, 8) == 0x400000FF;
    }

    private static String presentationHex(
        byte[] bytes)
    {
        StringBuilder text =
            new StringBuilder(bytes.length * 2);

        for (byte value : bytes) {

            text.append(Character.forDigit(
                (value & 255) >>> 4, 16));

            text.append(Character.forDigit(
                value & 15, 16));
        }

        return text.toString();
    }

    private static PresentationFrames parsePresentation(
        String response)
        throws Exception
    {
        if (response.length() > 6300000)
            throw new IOException(
                "Presentation response limit exceeded");

        java.util.HashMap<String,String> headers =
            new java.util.HashMap<>();

        java.util.ArrayList<String> records =
            new java.util.ArrayList<>();

        boolean hostSuccess = false;
        boolean commandSuccess = false;
        boolean complete = false;

        for (String line : response.split("\\r?\\n")) {

            if (line.equals("OUTPUT_TRUNCATED=YES"))
                throw new IOException(
                    "Presentation transport truncated");

            if (line.equals("CORE_HOST_EXECUTION=PASS"))
                hostSuccess = true;

            if (line.equals("CORE_COMMAND_STATUS=SUCCESS"))
                commandSuccess = true;

            if (line.startsWith("STREAM_")) {

                if (complete)
                    throw new IOException(
                        "Unexpected stream header");

                int equal = line.indexOf('=');

                if (equal < 0 ||
                    headers.put(
                        line.substring(0, equal),
                        line.substring(equal + 1)) != null)
                {
                    throw new IOException(
                        "Invalid stream header");
                }

                if (line.equals("STREAM_END=COMPLETE"))
                    complete = true;

            } else if (line.startsWith("FRAME=")) {

                if (complete || records.size() >= 64)
                    throw new IOException(
                        "Invalid frame count");

                records.add(line);
            }
        }

        if (!hostSuccess ||
            !commandSuccess ||
            !complete ||
            !"EVIX_RGBA_BASE64_V1".equals(
                headers.get("STREAM_FORMAT")))
        {
            throw new IOException(
                "Presentation stream unsuccessful");
        }

        int width = Integer.parseInt(
            headers.get("STREAM_WIDTH"));

        int height = Integer.parseInt(
            headers.get("STREAM_HEIGHT"));

        int count = Integer.parseInt(
            headers.get("STREAM_COUNT"));

        if (width < 1 || width > 128 ||
            height < 1 || height > 128 ||
            count < 1 || count > 64 ||
            records.size() != count)
        {
            throw new IOException(
                "Invalid presentation dimensions");
        }

        int frameBytes = width * height * 4;

        long totalBytes = (long)frameBytes * count;

        if (totalBytes > 4194304 ||
            Integer.parseInt(
                headers.get("STREAM_FRAME_BYTES"))
                    != frameBytes ||
            Long.parseLong(
                headers.get("STREAM_TOTAL_BYTES"))
                    != totalBytes)
        {
            throw new IOException(
                "Invalid presentation byte count");
        }

        PresentationFrames result =
            new PresentationFrames(
                width, height, count);

        MessageDigest sequence =
            MessageDigest.getInstance("SHA-256");

        MessageDigest individual =
            MessageDigest.getInstance("SHA-256");

        for (int i = 0; i < count; i++) {

            String[] fields =
                records.get(i).split(" ", 4);

            if (fields.length != 4 ||
                !fields[0].equals("FRAME=" + i) ||
                !fields[1].startsWith("TIME=") ||
                !fields[2].startsWith("SHA256=") ||
                !fields[3].startsWith("RGBA_BASE64="))
            {
                throw new IOException(
                    "Invalid presentation frame");
            }

            double time = Double.parseDouble(
                fields[1].substring(5));

            if (!Double.isFinite(time))
                throw new IOException(
                    "Invalid presentation time");

            byte[] pixels =
                java.util.Base64.getDecoder().decode(
                    fields[3].substring(12));

            if (pixels.length != frameBytes ||
                !presentationHex(
                    individual.digest(pixels))
                    .equals(fields[2].substring(7)))
            {
                throw new IOException(
                    "Presentation frame hash mismatch");
            }

            sequence.update(pixels);

            result.frames[i] = pixels;
        }

        if (!presentationHex(sequence.digest()).equals(
                headers.get("STREAM_SHA256")))
            throw new IOException(
                "Presentation sequence hash mismatch");

        return result;
    }

    private static final class PresentationPlayback
        implements Runnable
    {
        private final PresentationFrames sequence;
        private final android.app.Dialog dialog;
        private final ImageView view;
        private final android.graphics.Bitmap bitmap;
        private final android.os.Handler handler;
        private final int[] argb;
        private final long interval;

        private int index;
        private boolean stopped;

        PresentationPlayback(
            PresentationFrames sequence,
            android.app.Dialog dialog,
            ImageView view,
            long interval)
        {
            this.sequence = sequence;
            this.dialog = dialog;
            this.view = view;
            this.interval = interval;

            bitmap =
                android.graphics.Bitmap.createBitmap(
                    sequence.width,
                    sequence.height,
                    android.graphics.Bitmap.Config.ARGB_8888);

            argb =
                new int[sequence.width * sequence.height];

            handler =
                new android.os.Handler(
                    android.os.Looper.getMainLooper());

            view.setImageBitmap(bitmap);
        }

        void stop() {

            stopped = true;

            handler.removeCallbacks(this);

            view.setImageDrawable(null);
        }

        @Override
        public void run() {

            if (stopped ||
                !dialog.isShowing() ||
                index >= sequence.frames.length)
                return;

            byte[] rgba = sequence.frames[index];

            for (int i = 0; i < argb.length; i++)
                argb[i] = rgbaToArgb(rgba, i * 4);

            bitmap.setPixels(
                argb,
                0,
                sequence.width,
                0,
                0,
                sequence.width,
                sequence.height);

            view.invalidate();

            index++;

            if (index < sequence.frames.length)
                handler.postDelayed(this, interval);
        }
    }

    private void closePresentation() {

        if (presentationDialog != null) {

            presentationDialog.dismiss();

            presentationDialog = null;
        }
    }

    private void showPresentation(
        PresentationFrames sequence,
        long interval)
    {
        if (isDestroyed() || isFinishing())
            return;

        closePresentation();

        final ImageView view = new ImageView(this);

        view.setBackgroundColor(Color.BLACK);

        view.setScaleType(
            ImageView.ScaleType.FIT_CENTER);

        final android.app.Dialog dialog =
            new android.app.Dialog(
                this,
                android.R.style
                    .Theme_Black_NoTitleBar_Fullscreen);

        dialog.setContentView(view);

        dialog.setCancelable(true);

        final PresentationPlayback playback =
            new PresentationPlayback(
                sequence, dialog, view, interval);

        view.setOnClickListener(v -> dialog.dismiss());

        dialog.setOnDismissListener(d -> {

            playback.stop();

            if (presentationDialog == dialog)
                presentationDialog = null;
        });

        presentationDialog = dialog;

        dialog.show();

        playback.run();

        append("PRESENTATION_FRAMES=" +
            sequence.frames.length);

        append("PRESENTATION_WIDTH=" +
            sequence.width);

        append("PRESENTATION_HEIGHT=" +
            sequence.height);

        append("PRESENTATION_TRANSPORT=VERIFIED");
        append("PRESENTATION_BITMAP=CREATED");
        append("PRESENTATION_WINDOW=OPEN");
    }

    private void presentCommand(String command) {

        if (command.equals("present")) {

            append("present WIDTH HEIGHT START STEP COUNT [CAMERA]");
            append("present selftest");

            return;
        }

        if (command.equals("present selftest")) {

            append("PRESENTATION_RGBA_ARGB=" +
                (presentationSelftest()
                    ? "PASS" : "FAIL"));

            return;
        }

        if (persistentCore != null || busy) {

            append("PRESENTATION_RUNTIME_BUSY");

            return;
        }

        String[] parts =
            command.trim().split("\\s+");

        if (parts.length != 6 &&
            parts.length != 13 &&
            parts.length != 14)
        {
            append("PRESENTATION_INVALID_ARGUMENTS");
            return;
        }

        final long interval;

        try {

            int width = Integer.parseInt(parts[1]);
            int height = Integer.parseInt(parts[2]);

            double start = Double.parseDouble(parts[3]);
            double step = Double.parseDouble(parts[4]);

            int count = Integer.parseInt(parts[5]);

            if (width < 1 || width > 128 ||
                height < 1 || height > 128 ||
                count < 1 || count > 64 ||
                !Double.isFinite(start) ||
                !Double.isFinite(step))
                throw new IllegalArgumentException();

            for (int i = 1; i < parts.length; i++) {

                if (!parts[i].matches(
                    "[+-]?(?:[0-9]+(?:\\.[0-9]*)?|\\.[0-9]+)(?:[eE][+-]?[0-9]+)?"))
                    throw new IllegalArgumentException();

                if (!Double.isFinite(
                        Double.parseDouble(parts[i])))
                    throw new IllegalArgumentException();
            }

            interval = step == 0 ? 100 :
                Math.max(16, Math.min(10000,
                    Math.round(Math.abs(step) * 1000)));

        } catch (Exception ex) {

            append("PRESENTATION_INVALID_ARGUMENTS");

            return;
        }

        if (!RuntimeProcess.acquire()) {

            append("PRESENTATION_RUNTIME_BUSY");

            return;
        }

        busy = true;

        final String operation =
            "present:" +
            String.join(" ",
                Arrays.copyOfRange(
                    parts, 1, parts.length));

        Thread worker = new Thread(() -> {

            PresentationFrames decoded = null;
            String failure = null;

            try {

                decoded = parsePresentation(
                    RuntimeProcess.execute(
                        getApplicationContext(),
                        operation));

            } catch (Throwable ex) {

                failure = ex.toString();

            } finally {

                RuntimeProcess.release();
            }

            final PresentationFrames result = decoded;
            final String error = failure;

            runOnUiThread(() -> {

                busy = false;

                if (isDestroyed() ||
                    isFinishing() ||
                    !VisionService.activityVisible)
                    return;

                if (error != null) {

                    append("PRESENTATION_ERROR=" + error);

                    return;
                }

                try {

                    showPresentation(result, interval);

                } catch (Exception ex) {

                    closePresentation();

                    append("PRESENTATION_ERROR=" + ex);
                }
            });

        }, "EVIX-presentation");

        try {

            worker.start();

        } catch (RuntimeException ex) {

            busy = false;

            RuntimeProcess.release();

            append("PRESENTATION_ERROR=" + ex);
        }
    }
    private void executeInput() {
        String command = input.getText().toString().trim();

        if (command.isEmpty())
            return;

        if (busy) {
            append("HOST_BUSY");
            return;
        }

        input.setText("");
        append("EVIX $ " + command);


        if (command.equals("html")) {
            append("html <filename.html>");
            append("Import HTML and local dependencies first.");
            return;
        }

        if (command.startsWith("html ")) {

            try {

                HtmlOverlay.open(
                    this,
                    command.substring(5).trim());

                append("HTML_OVERLAY_OPENED");

            } catch (Exception ex) {

                append("HTML_ERROR=" +
                    ex.getClass().getSimpleName() +
                    ": " + ex.getMessage());
            }

            return;
        }




        if (command.equals("import") ||
            command.startsWith("import ")) {

            routeSafImport(command);
            return;
        }

        if (command.equals("eim")) {
            append("EIM=" + DISPLAY_MODES[displayMode]);
            append("eim normal|status|navigation|full");
            return;
        }

        if (command.startsWith("eim ")) {
            String requested =
                command.substring(4).trim();

            for (int i = 0;
                 i < DISPLAY_MODES.length; i++) {
                if (DISPLAY_MODES[i].equals(requested)) {
                    setDisplayMode(i);
                    return;
                }
            }

            append("EIM_INVALID_MODE");
            return;
        }

        if (command.equals("ev")) {
            append("ev start | ev status | ev stop");
            return;
        }

        if (command.equals("ev status")) {
            append(VisionService.status());
            return;
        }

        if (command.equals("ev stop")) {
            stopService(new android.content.Intent(
                this, VisionService.class));
            append("EV_STOP_REQUESTED");
            return;
        }

        if (command.equals("ev start")) {

            if (VisionService.active()) {
                append("EV_ALREADY_ACTIVE");
                return;
            }

            try {
                android.media.projection.MediaProjectionManager
                    manager = getSystemService(
                        android.media.projection
                            .MediaProjectionManager.class);

                startActivityForResult(
                    manager.createScreenCaptureIntent(), 989);

                append("EV_CONSENT_REQUESTED");

            } catch (Exception ex) {
                append("EV_START_ERROR=" + ex);
            }

            return;
        }

        if (command.equals("ev camera")) {
            append("EV_CAMERA_PERMISSION=" +
                (cameraPermitted() ? "GRANTED" : "NOT_GRANTED"));
            append("ev camera list | ev camera permit");
            append("ev camera start ID [W H FPS]");
            append("ev camera status | ev camera stop");
            return;
        }

        if (command.equals("ev camera list")) {
            inspectCameras();
            return;
        }

        if (command.equals("ev camera permit")) {
            if (cameraPermitted()) {
                append("EV_CAMERA_PERMISSION=GRANTED");
            } else {
                requestPermissions(
                    new String[] {
                        android.Manifest.permission.CAMERA
                    }, 991);

                append("EV_CAMERA_PERMISSION_REQUESTED");
            }
            return;
        }

        if (command.equals("ev camera status")) {
            append(CameraService.status());
            return;
        }

        if (command.equals("ev camera stop")) {
            stopService(new android.content.Intent(
                this, CameraService.class));

            append("EV_CAMERA_STOP_REQUESTED");
            return;
        }

        if (command.equals("ev camera start") ||
            command.startsWith("ev camera start ")) {

            startCameraSensor(command);
            return;
        }

        if (command.equals("exit") &&
            persistentCore != null) {

            routePersistentCore(command);
            return;
        }

        if (command.equals("exit")) {
            exitEvix();
            return;
        }

        if (command.equals("man") ||
            command.startsWith("man ")) {

            showManual(command.length() == 3 ?
                "" : command.substring(4).trim());

            return;
        }

        if (command.equals("atl") ||
            command.startsWith("atl ")) {

            atlCommand(command);
            return;
        }

        if (command.equals("apk") ||
            command.equals("apk status")) {

            append("EV_APT=EMBEDDED");
            append("EV_APT_RUNTIME=PROCESS_AVAILABLE");
            append("EV_APT_MANAGED_EXECUTION=RUN_APK_INFO");

            try {
                for (String file :
                    getAssets().list("evapt")) {

                    append("EV_APT_ASSET=" + file);
                }
            } catch (Exception ex) {
                append("EV_APT_ERROR=" + ex);
            }

            append("Use man apk.");
            return;
        }

        if (command.equals("present") ||
            command.startsWith("present ")) {

            presentCommand(command);

            return;
        }

        if (routePersistentCore(command))
            return;

        if (command.equals("core")) {

            append("CORE_RUNTIME=AVAILABLE");
            append("CORE_SESSION_MODE=ONE_SHOT");
            append("Usage: core COMMAND");
            append("core start - persistent session");
            append("core stop - force session termination");
            append("core status - session state");
            append("Example: core echo Hello");
            append("PTY=LAUNCHER_AVAILABLE");
            return;
        }

        if (command.startsWith("core ")) {

            if (!RuntimeProcess.acquire()) {
                append("CORE_RUNTIME_BUSY");
                return;
            }

            append("CORE_RUNTIME_STARTING");

            Thread worker = new Thread(
                new ManagedRuntimeTask(
                    this,
                    "core:" + command.substring(5)),
                "EVIX-core-runtime");

            try {
                worker.start();
            }
            catch (RuntimeException ex) {
                RuntimeProcess.release();
                append("CORE_RUNTIME_ERROR=" + ex);
            }

            return;
        }

        if (command.equals("apk info") ||
            command.equals("apk list") ||
            command.equals("apk hash") ||
            command.equals("apk manifest") ||
            command.equals("apk resources")) {

            if (!RuntimeProcess.acquire()) {
                append("EV_APT_RUNTIME_BUSY");
                return;
            }

            append("EV_APT_RUNTIME_STARTING");

            Thread worker = new Thread(
                new ManagedRuntimeTask(
                    this, command.substring(4)),
                "EVIX-managed-runtime");

            try {
                worker.start();
            }
            catch (RuntimeException ex) {
                RuntimeProcess.release();
                append("EV_APT_RUNTIME_ERROR=" + ex);
            }

            return;
        }

        if (routeApkInstaller(command))
            return;

        if (command.startsWith("apk ")) {

            append("EV_APT_RUNTIME_NOT_CONNECTED");
            append("Use apk status or man apk.");
            return;
        }

        switch (command) {
            case "help":
                append("help version host verify storage");
                append("present WIDTH HEIGHT START STEP COUNT [CAMERA]");
                append("present selftest");
                append("import | import list | import verify | import help");
                append("export | export home | export knowledge | export help");
                append("apk [status]");
                append("apk permit");
                append("apk preflight FILE");
                append("apk permit request");
                append("apk install FILE");
                append("apk install-status");
                append("apk sessions");
                append("apk cancel ID");
                append("selftest uname id pwd clear");
                append("exit man [COMMAND]");
                append("ev start|status|stop");
                append("ev camera | list | permit");
                append("ev camera start ID [W H FPS]");
                append("ev camera status|stop");
                append("eim normal|status|navigation|full");
                append("atl on|off|reset|width PERCENT");
                append("atl buttons auto|hide|portrait|landscape|show");
                append("copy");
                break;

            case "version":
                append("EVIX.Android 0.2.28");
                append("HOST_BUILD=007F9");
                append("HOST_VERSION=0.2.28-host.9");
                break;

            case "host":
                append("ANDROID_API=" +
                    Build.VERSION.SDK_INT);
                append("ABI=" + Build.SUPPORTED_ABIS[0]);
                append("PACKAGE=" + getPackageName());
                append("RUNTIME=CORE_SESSION_AVAILABLE");
                break;

            case "verify":
                runTask(this::verifyCore);
                break;

            case "storage":
                append(getFilesDir().getAbsolutePath());
                append("FREE_BYTES=" +
                    getFilesDir().getUsableSpace());
                break;

            case "selftest":
                runTask(this::storageTest);
                break;

            case "uname":
                runTask(() -> systemCommand("uname", "-a"));
                break;

            case "id":
                runTask(() -> systemCommand("id"));
                break;

            case "pwd":
                runTask(() -> systemCommand("pwd"));
                break;

            case "export":
                SafExport.launch(this, "file");
                break;

            case "export home":
                SafExport.launch(this, "home");
                break;

            case "export knowledge":
                SafExport.launch(this, "knowledge");
                break;

            case "export help":
                append(SafExport.help());
                break;

            case "copy":
                copyTerminal();
                break;

            case "clear":
                history.setLength(0);
                output.setText("");
                break;

            default:
                append("EVIX_RUNTIME_NOT_CONNECTED");
                append("Type help.");
        }
    }


    private long apkVersion(
        android.content.pm.PackageInfo info
    ) {
        if (Build.VERSION.SDK_INT >= 28)
            return info.getLongVersionCode();

        return Integer.toUnsignedLong(info.versionCode);
    }

    private java.util.TreeSet<String> apkCertificates(
        android.content.pm.PackageInfo info
    ) throws Exception {

        android.content.pm.Signature[] signatures;

        if (Build.VERSION.SDK_INT >= 28) {

            if (info.signingInfo == null)
                throw new IOException(
                    "Signing information unavailable");

            signatures =
                info.signingInfo.getApkContentsSigners();

        } else {
            signatures = info.signatures;
        }

        if (signatures == null ||
            signatures.length == 0)
            throw new IOException(
                "No signing certificates");

        java.util.TreeSet<String> result =
            new java.util.TreeSet<>();

        for (android.content.pm.Signature signature :
            signatures) {

            byte[] digest =
                MessageDigest.getInstance("SHA-256")
                    .digest(signature.toByteArray());

            StringBuilder hex = new StringBuilder();

            for (byte value : digest) {
                hex.append(
                    Character.forDigit(
                        (value & 255) >>> 4, 16));

                hex.append(
                    Character.forDigit(
                        value & 15, 16));
            }

            result.add(hex.toString());
        }

        return result;
    }

    private String apkAndroidPreflight(
        String relative
    ) throws Exception {

        if (relative.isEmpty() ||
            new File(relative).isAbsolute())
            throw new IOException(
                "Use a relative HOME path");

        File home = new File(
            getFilesDir(), "home")
                .getCanonicalFile();

        File file = new File(
            home, relative).getCanonicalFile();

        if (!file.getPath().startsWith(
                home.getPath() + File.separator))
            throw new IOException(
                "Path outside EVIX HOME");

        if (!file.isFile() ||
            !file.canRead() ||
            file.length() <= 0)
            throw new IOException(
                "APK file unavailable");

        android.content.pm.PackageManager pm =
            getPackageManager();

        int flags = Build.VERSION.SDK_INT >= 28
            ? android.content.pm.PackageManager
                .GET_SIGNING_CERTIFICATES
            : android.content.pm.PackageManager
                .GET_SIGNATURES;

        android.content.pm.PackageInfo update =
            pm.getPackageArchiveInfo(
                file.getPath(), flags);

        if (update == null ||
            update.applicationInfo == null)
            throw new IOException(
                "Android rejected APK parsing");

        android.content.pm.PackageInfo current =
            pm.getPackageInfo(
                getPackageName(), flags);

        java.util.TreeSet<String> currentSigners =
            apkCertificates(current);

        java.util.TreeSet<String> updateSigners =
            apkCertificates(update);

        boolean samePackage =
            getPackageName().equals(update.packageName);

        boolean newer =
            apkVersion(update) > apkVersion(current);

        boolean sameSigners =
            currentSigners.equals(updateSigners);

        boolean sdkCompatible =
            update.applicationInfo.minSdkVersion
                <= Build.VERSION.SDK_INT;

        boolean authorized =
            pm.canRequestPackageInstalls();

        StringBuilder report =
            new StringBuilder();

        report.append("APK_ANDROID_PARSE=PASS\n");

        report.append("APK_BYTES=")
            .append(file.length()).append('\n');

        report.append("CURRENT_PACKAGE=")
            .append(current.packageName).append('\n');

        report.append("UPDATE_PACKAGE=")
            .append(update.packageName).append('\n');

        report.append("CURRENT_VERSION_CODE=")
            .append(apkVersion(current)).append('\n');

        report.append("UPDATE_VERSION_CODE=")
            .append(apkVersion(update)).append('\n');

        report.append("DEVICE_SDK=")
            .append(Build.VERSION.SDK_INT).append('\n');

        report.append("UPDATE_MIN_SDK=")
            .append(update.applicationInfo.minSdkVersion)
            .append('\n');

        report.append("UPDATE_TARGET_SDK=")
            .append(update.applicationInfo.targetSdkVersion)
            .append('\n');

        for (String signer : currentSigners)
            report.append("CURRENT_SIGNER_SHA256=")
                .append(signer).append('\n');

        for (String signer : updateSigners)
            report.append("UPDATE_SIGNER_SHA256=")
                .append(signer).append('\n');

        report.append("PACKAGE_IDENTITY=")
            .append(samePackage ? "PASS" : "FAIL")
            .append('\n');

        report.append("VERSION_PROGRESSION=")
            .append(newer ? "PASS" : "FAIL")
            .append('\n');

        report.append("EXACT_SIGNER_CONTINUITY=")
            .append(sameSigners ? "PASS" : "FAIL")
            .append('\n');

        report.append("MINIMUM_SDK_COMPATIBILITY=")
            .append(sdkCompatible ? "PASS" : "FAIL")
            .append('\n');

        report.append("INSTALLATION_AUTHORIZATION=")
            .append(authorized ? "GRANTED" : "DENIED")
            .append('\n');

        boolean passed =
            samePackage &&
            newer &&
            sameSigners &&
            sdkCompatible;

        report.append("APK_ANDROID_PREFLIGHT=")
            .append(passed ? "PASS" : "FAIL")
            .append('\n');

        report.append("INSTALL_SESSION=NOT_CREATED\n");

        report.append("INSTALLATION=NOT_ATTEMPTED\n");

        return report.toString();
    }


    private static final String APK_RESULT_ACTION =
        "org.evix.android.APK_INSTALL_RESULT";

    private static final String APK_SESSION_KEY =
        "apk_session";

    private static final String APK_STATE_KEY =
        "apk_state";

    private static final String APK_MESSAGE_KEY =
        "apk_message";

    private static final String APK_STATUS_KEY =
        "apk_status_code";

    private static final String APK_OTHER_KEY =
        "apk_other_package";

    private static android.content.SharedPreferences
        apkPreferences(Context context) {

        return context.getSharedPreferences(
            "MainActivity", Context.MODE_PRIVATE);
    }

    private static void saveApkState(
        Context context,
        int session,
        String state,
        int status,
        String message,
        String other
    ) {

        boolean saved = apkPreferences(context)
            .edit()
            .putInt(APK_SESSION_KEY, session)
            .putString(APK_STATE_KEY, state)
            .putInt(APK_STATUS_KEY, status)
            .putString(APK_MESSAGE_KEY,
                message == null ? "" : message)
            .putString(APK_OTHER_KEY,
                other == null ? "" : other)
            .commit();

        if (!saved)
            throw new IllegalStateException(
                "Cannot persist installation state");
    }

    public static final class ApkResult
        extends android.content.BroadcastReceiver {

        @Override
        public void onReceive(
            Context context,
            android.content.Intent intent
        ) {

            if (!APK_RESULT_ACTION.equals(
                    intent.getAction()))
                return;

            android.content.SharedPreferences prefs =
                apkPreferences(context);

            int expected = prefs.getInt(
                APK_SESSION_KEY, -1);

            int session = intent.getIntExtra(
                android.content.pm.PackageInstaller
                    .EXTRA_SESSION_ID, -1);

            if (session < 0 || session != expected)
                return;

            int status = intent.getIntExtra(
                android.content.pm.PackageInstaller
                    .EXTRA_STATUS, Integer.MIN_VALUE);

            if (status == Integer.MIN_VALUE)
                return;

            String message = intent.getStringExtra(
                android.content.pm.PackageInstaller
                    .EXTRA_STATUS_MESSAGE);

            String other = intent.getStringExtra(
                android.content.pm.PackageInstaller
                    .EXTRA_OTHER_PACKAGE_NAME);

            if (status ==
                android.content.pm.PackageInstaller
                    .STATUS_PENDING_USER_ACTION) {

                saveApkState(
                    context, session,
                    "USER_ACTION_REQUIRED",
                    status, message, other);

                android.content.Intent confirmation =
                    intent.getParcelableExtra(
                        android.content.Intent.EXTRA_INTENT);

                if (confirmation != null) {

                    try {
                        confirmation.addFlags(
                            android.content.Intent
                                .FLAG_ACTIVITY_NEW_TASK);

                        context.startActivity(
                            confirmation);

                    } catch (Exception ex) {

                        saveApkState(
                            context, session,
                            "CONFIRMATION_LAUNCH_FAILED",
                            status, ex.toString(), other);
                    }
                }

                return;
            }

            saveApkState(
                context,
                session,
                status ==
                    android.content.pm.PackageInstaller
                        .STATUS_SUCCESS
                    ? "SUCCESS" : "FAILURE",
                status,
                message,
                other);
        }
    }

    private String apkInstallationStatus() {

        android.content.SharedPreferences prefs =
            apkPreferences(this);

        int session = prefs.getInt(
            APK_SESSION_KEY, -1);

        StringBuilder report =
            new StringBuilder();

        report.append("INSTALL_SESSION_ID=")
            .append(session).append('\n');

        report.append("INSTALL_STATE=")
            .append(prefs.getString(
                APK_STATE_KEY, "NONE"))
            .append('\n');

        report.append("INSTALL_STATUS_CODE=")
            .append(prefs.getInt(
                APK_STATUS_KEY, Integer.MIN_VALUE))
            .append('\n');

        report.append("INSTALL_STATUS_MESSAGE=")
            .append(prefs.getString(
                APK_MESSAGE_KEY, ""))
            .append('\n');

        report.append("INSTALL_OTHER_PACKAGE=")
            .append(prefs.getString(
                APK_OTHER_KEY, ""))
            .append('\n');

        if (session >= 0) {

            android.content.pm.PackageInstaller
                .SessionInfo info =
                getPackageManager()
                    .getPackageInstaller()
                    .getSessionInfo(session);

            report.append("INSTALL_SESSION_PRESENT=")
                .append(info != null ? "YES" : "NO")
                .append('\n');

            if (info != null) {

                report.append("INSTALL_SESSION_ACTIVE=")
                    .append(info.isActive())
                    .append('\n');

                if (Build.VERSION.SDK_INT >= 31) {

                    report.append("INSTALL_SESSION_COMMITTED=")
                        .append(info.isCommitted())
                        .append('\n');

                    report.append("INSTALL_SESSION_SEALED=")
                        .append(info.isSealed())
                        .append('\n');
                }

                report.append("INSTALL_PROGRESS=")
                    .append(info.getProgress())
                    .append('\n');
            }
        }

        return report.toString();
    }

    private String apkInstall(String relative)
        throws Exception {

        if (!getPackageManager()
                .canRequestPackageInstalls())
            throw new IOException(
                "Installation permission required");

        if (relative.isEmpty() ||
            new File(relative).isAbsolute())
            throw new IOException(
                "Use a relative HOME path");

        File home = new File(
            getFilesDir(), "home")
                .getCanonicalFile();

        File source = new File(
            home, relative).getCanonicalFile();

        if (!source.getPath().startsWith(
                home.getPath() + File.separator))
            throw new IOException(
                "Path outside EVIX HOME");

        if (!source.isFile() ||
            source.length() <= 0 ||
            source.length() > 1073741824L)
            throw new IOException(
                "Invalid APK source size");

        android.content.pm.PackageInstaller installer =
            getPackageManager().getPackageInstaller();

        if (!installer.getMySessions().isEmpty())
            throw new IOException(
                "Existing installation session: " +
                "inspect apk install-status");

        File snapshot = File.createTempFile(
            "evapt-", ".apk", getCacheDir());

        int id = -1;
        boolean committed = false;

        try {

            long copied = 0;

            try (
                FileInputStream in =
                    new FileInputStream(source);

                FileOutputStream out =
                    new FileOutputStream(snapshot)
            ) {

                byte[] buffer = new byte[65536];

                int n;

                while ((n = in.read(buffer)) != -1) {

                    copied += n;

                    if (copied > 1073741824L)
                        throw new IOException(
                            "APK size limit exceeded");

                    out.write(buffer, 0, n);
                }

                out.getFD().sync();
            }

            if (copied == 0)
                throw new IOException("Empty APK");

            android.content.pm.PackageManager pm =
                getPackageManager();

            int flags = Build.VERSION.SDK_INT >= 28
                ? android.content.pm.PackageManager
                    .GET_SIGNING_CERTIFICATES
                : android.content.pm.PackageManager
                    .GET_SIGNATURES;

            android.content.pm.PackageInfo update =
                pm.getPackageArchiveInfo(
                    snapshot.getPath(), flags);

            android.content.pm.PackageInfo current =
                pm.getPackageInfo(
                    getPackageName(), flags);

            if (update == null ||
                update.applicationInfo == null ||
                !getPackageName().equals(
                    update.packageName) ||
                apkVersion(update) <=
                    apkVersion(current) ||
                !apkCertificates(current).equals(
                    apkCertificates(update)) ||
                update.applicationInfo.minSdkVersion >
                    Build.VERSION.SDK_INT)
                throw new IOException(
                    "APK update preflight rejected");

            android.content.pm.PackageInstaller
                .SessionParams params =
                new android.content.pm.PackageInstaller
                    .SessionParams(
                        android.content.pm.PackageInstaller
                            .SessionParams.MODE_FULL_INSTALL);

            params.setAppPackageName(
                getPackageName());

            params.setSize(copied);

            if (Build.VERSION.SDK_INT >= 31)
                params.setRequireUserAction(
                    android.content.pm.PackageInstaller
                        .SessionParams.USER_ACTION_REQUIRED);

            id = installer.createSession(params);

            saveApkState(
                this, id, "WRITING",
                Integer.MIN_VALUE, "", "");

            try (
                android.content.pm.PackageInstaller
                    .Session session =
                    installer.openSession(id)
            ) {

                try (
                    FileInputStream in =
                        new FileInputStream(snapshot);

                    OutputStream out =
                        session.openWrite(
                            "base.apk", 0, copied)
                ) {

                    byte[] buffer = new byte[65536];

                    int n;

                    while ((n = in.read(buffer)) != -1)
                        out.write(buffer, 0, n);

                    session.fsync(out);
                }

                android.content.Intent result =
                    new android.content.Intent(
                        this, ApkResult.class);

                result.setAction(APK_RESULT_ACTION);

                int pendingFlags =
                    android.app.PendingIntent
                        .FLAG_UPDATE_CURRENT;

                if (Build.VERSION.SDK_INT >= 31)
                    pendingFlags |=
                        android.app.PendingIntent
                            .FLAG_MUTABLE;

                android.app.PendingIntent pending =
                    android.app.PendingIntent
                        .getBroadcast(
                            this, id,
                            result, pendingFlags);

                saveApkState(
                    this, id, "COMMIT_REQUESTED",
                    Integer.MIN_VALUE, "", "");

                session.commit(
                    pending.getIntentSender());

                committed = true;
            }

            return
                "INSTALL_SESSION_ID=" + id + "\n" +
                "INSTALL_SESSION_COMMITTED=YES\n" +
                "INSTALL_RESULT=PENDING\n" +
                "Use apk install-status.";

        } catch (Exception ex) {

            if (id >= 0 && !committed) {

                try {
                    installer.abandonSession(id);

                    saveApkState(
                        this, id, "ABANDONED",
                        Integer.MIN_VALUE,
                        ex.toString(), "");

                } catch (Exception recovery) {
                    ex.addSuppressed(recovery);
                }
            }

            throw ex;

        } finally {
            snapshot.delete();
        }
    }


    private String apkSessions() {

        android.content.pm.PackageInstaller installer =
            getPackageManager().getPackageInstaller();

        java.util.List<
            android.content.pm.PackageInstaller.SessionInfo
        > sessions = installer.getMySessions();

        StringBuilder report =
            new StringBuilder();

        for (android.content.pm.PackageInstaller
                .SessionInfo info : sessions) {

            report.append("SESSION_ID=")
                .append(info.getSessionId())
                .append('\n');

            report.append("SESSION_PACKAGE=")
                .append(info.getAppPackageName())
                .append('\n');

            report.append("SESSION_ACTIVE=")
                .append(info.isActive())
                .append('\n');

            report.append("SESSION_PROGRESS=")
                .append(info.getProgress())
                .append('\n');

            if (Build.VERSION.SDK_INT >= 31) {

                report.append("SESSION_COMMITTED=")
                    .append(info.isCommitted())
                    .append('\n');

                report.append("SESSION_SEALED=")
                    .append(info.isSealed())
                    .append('\n');
            }

            report.append('\n');
        }

        report.append("INSTALL_SESSIONS=")
            .append(sessions.size())
            .append('\n');

        return report.toString();
    }

    private String apkCancelSession(String argument)
        throws Exception {

        int id = Integer.parseInt(argument);

        if (id < 0)
            throw new IOException(
                "Invalid session identifier");

        android.content.pm.PackageInstaller installer =
            getPackageManager().getPackageInstaller();

        android.content.pm.PackageInstaller.SessionInfo
            selected = null;

        for (android.content.pm.PackageInstaller
                .SessionInfo info :
                    installer.getMySessions()) {

            if (info.getSessionId() == id) {
                selected = info;
                break;
            }
        }

        if (selected == null)
            throw new IOException(
                "Owned installation session not found");

        if (selected.isActive())
            throw new IOException(
                "Cannot cancel an active session");

        if (Build.VERSION.SDK_INT < 31)
            throw new IOException(
                "Safe cancellation requires API 31");

        if (selected.isCommitted() ||
            selected.isSealed())
            throw new IOException(
                "Committed or sealed session");

        installer.abandonSession(id);

        return
            "INSTALL_SESSION_ID=" + id + "\n" +
            "SESSION_ABANDON_REQUEST=PASS\n" +
            "INSTALLED_APPLICATION_REMOVAL=NOT_REQUESTED\n" +
            "Use apk sessions and apk install-status.";
    }

    private boolean routeApkInstaller(
        String command
    ) {

        if (command.equals("apk sessions")) {

            append(apkSessions());
            return true;
        }

        if (command.startsWith("apk cancel ")) {

            if (persistentCore != null || busy) {

                append("APK_INSTALLER_BUSY");
                return true;
            }

            final String argument =
                command.substring(
                    "apk cancel ".length()).trim();

            runTask(() ->
                apkCancelSession(argument));

            return true;
        }

        if (command.equals("apk install-status")) {

            append(apkInstallationStatus());
            return true;
        }

        if (command.equals("apk permit request")) {

            try {

                android.content.Intent settings =
                    new android.content.Intent(
                        android.provider.Settings
                            .ACTION_MANAGE_UNKNOWN_APP_SOURCES,
                        android.net.Uri.parse(
                            "package:" + getPackageName()));

                startActivity(settings);

            } catch (Exception ex) {
                append("APK_PERMISSION_ERROR=" + ex);
            }

            return true;
        }

        if (command.startsWith("apk install ")) {

            if (persistentCore != null || busy) {

                append("APK_INSTALLER_BUSY");
                return true;
            }

            final String relative =
                command.substring(
                    "apk install ".length()).trim();

            runTask(() -> apkInstall(relative));

            return true;
        }

        if (command.equals("apk permit")) {

            append("INSTALLATION_AUTHORIZATION=" +
                (getPackageManager()
                    .canRequestPackageInstalls()
                    ? "GRANTED" : "DENIED"));

            append("INSTALLATION=NOT_ATTEMPTED");

            return true;
        }

        if (command.startsWith("apk preflight ")) {

            if (persistentCore != null || busy) {

                append("APK_PREFLIGHT_BUSY");
                return true;
            }

            final String relative =
                command.substring(
                    "apk preflight ".length()).trim();

            runTask(() ->
                apkAndroidPreflight(relative));

            return true;
        }

        return false;
    }

    private void routeSafImport(String command) {

        if (command.equals("import help")) {
            append(SafImport.help());
            return;
        }

        if (!command.equals("import") &&
            !command.equals("import list") &&
            !command.equals("import verify")) {
            append("IMPORT_INVALID_COMMAND");
            append(SafImport.help());
            return;
        }

        if (persistentCore != null) {
            append("IMPORT_REQUIRES_CORE_CLOSED");
            return;
        }

        if (safPickerPending) {
            append("IMPORT_PICKER_ALREADY_OPEN");
            return;
        }

        if (!RuntimeProcess.acquire()) {
            append("IMPORT_RUNTIME_BUSY");
            return;
        }

        if (command.equals("import list") ||
            command.equals("import verify")) {

            startSafWorker(
                null,
                command.equals("import verify"));

            return;
        }

        RuntimeProcess.release();

        try {

            safPickerPending = true;

            startActivityForResult(
                SafImport.picker(),
                SafImport.REQUEST);

            append("IMPORT_PICKER_OPENED");

        } catch (Exception ex) {

            safPickerPending = false;

            append("IMPORT_PICKER_ERROR=" +
                ex.getClass().getSimpleName());
        }
    }

    private void handleSafResult(
        int result,
        android.content.Intent data
    ) {

        safPickerPending = false;

        if (result != RESULT_OK || data == null) {
            append("SAF_IMPORT=CANCELLED");
            return;
        }

        if (persistentCore != null || busy) {
            append("IMPORT_HOST_BUSY");
            return;
        }

        java.util.ArrayList<android.net.Uri> selected;

        try {

            selected = SafImport.selection(data);

        } catch (Exception ex) {

            append("IMPORT_SELECTION_ERROR=" +
                ex.getClass().getSimpleName());

            append("SAF_IMPORT=FAIL");
            return;
        }

        if (!RuntimeProcess.acquire()) {
            append("IMPORT_RUNTIME_BUSY");
            return;
        }

        startSafWorker(selected, false);
    }

    private void startSafWorker(
        java.util.ArrayList<android.net.Uri> selected,
        boolean verifyOnly
    ) {

        busy = true;

        append(verifyOnly ?
            "IMPORT_VERIFY_STARTING" :
            selected == null ?
                "IMPORT_LIST_STARTING" :
                "SAF_IMPORT_STARTING");

        final Context context =
            getApplicationContext();

        Thread worker = new Thread(() -> {

            String result;

            try {

                result = verifyOnly ?
                    SafImport.verify(context) :
                    selected == null ?
                        SafImport.list(context) :
                        SafImport.importFiles(
                            context, selected);

            } catch (Exception ex) {

                result = "SAF_IMPORT=FAIL\n" +
                    "IMPORT_ERROR=" +
                    ex.getClass().getSimpleName();
            }
            finally {
                RuntimeProcess.release();
            }

            final String message = result;

            runOnUiThread(() -> {

                busy = false;

                if (!isDestroyed() && !isFinishing())
                    append(message);
            });

        }, "EVIX-saf-import");

        try {

            worker.start();

        } catch (RuntimeException ex) {

            busy = false;

            RuntimeProcess.release();

            append("IMPORT_WORKER_ERROR=" +
                ex.getClass().getSimpleName());
        }
    }

    private interface HostTask {
        String run() throws Exception;
    }

    private void runTask(HostTask task) {
        if (busy)
            return;

        busy = true;

        new Thread(() -> {
            String result;

            try {
                result = task.run();
            } catch (Exception ex) {
                result = "HOST_ERROR=" +
                    ex.getClass().getSimpleName() +
                    ": " + ex.getMessage();
            }

            final String message = result;

            runOnUiThread(() -> {
                append(message);
                busy = false;
            });
        }).start();
    }

    private byte[] asset(String name) throws Exception {
        try (
            InputStream stream = getAssets().open(name);
            ByteArrayOutputStream data =
                new ByteArrayOutputStream()
        ) {
            byte[] buffer = new byte[4096];
            int count;

            while ((count = stream.read(buffer)) != -1) {
                if (data.size() + count > 1048576)
                    throw new IOException("Asset exceeds limit");

                data.write(buffer, 0, count);
            }

            return data.toByteArray();
        }
    }

    private String digest(byte[] data) throws Exception {
        byte[] hash =
            MessageDigest.getInstance("SHA-256")
                .digest(data);

        StringBuilder text = new StringBuilder(64);

        for (byte value : hash)
            text.append(String.format(
                java.util.Locale.ROOT,
                "%02x", value & 255));

        return text.toString();
    }

    private String verifyCore() throws Exception {
        byte[] core = asset("EVIX.dll");
        byte[] nativeCode = asset("evix-pty");

        String coreHash = digest(core);
        String nativeHash = digest(nativeCode);

        boolean valid =
            core.length == 283648 &&
            nativeCode.length == 18328 &&
            coreHash.equals(
                "2107f37627048b94544a7232afa8260780716c7aaf6ad9ee161df53bdb4bcda7") &&
            nativeHash.equals(
                "ebe3c6997fbd43b71b1633a9e9c35f01d64d7b04534d769c07f7a64080944c87");

        return "CORE_BYTES=" + core.length +
            "\nNATIVE_BYTES=" + nativeCode.length +
            "\nCORE_SHA256=" + coreHash +
            "\nNATIVE_SHA256=" + nativeHash +
            "\nEMBEDDED_CORE_INTEGRITY=" +
            (valid ? "PASS" : "FAIL");
    }

    private String storageTest() throws Exception {
        File file = File.createTempFile(
            "evix-", ".probe", getFilesDir());

        byte[] expected =
            "EVIX_STORAGE_TEST".getBytes(
                StandardCharsets.UTF_8);

        try {
            try (FileOutputStream stream =
                new FileOutputStream(file)) {

                stream.write(expected);
                stream.getFD().sync();
            }

            byte[] received =
                new byte[expected.length];

            try (DataInputStream stream =
                new DataInputStream(
                    new FileInputStream(file))) {

                stream.readFully(received);

                if (stream.read() != -1)
                    return "PRIVATE_STORAGE=FAIL";
            }

            return "PRIVATE_STORAGE=" +
                (Arrays.equals(expected, received)
                    ? "PASS" : "FAIL");
        } finally {
            file.delete();
        }
    }

    private String systemCommand(String... args)
        throws Exception {

        String[] command = args.clone();
        command[0] = "/system/bin/" + command[0];

        Process child = new ProcessBuilder(command)
            .directory(getFilesDir())
            .redirectErrorStream(true)
            .start();

        try {
            child.getOutputStream().close();

            StringBuilder result = new StringBuilder();

            try (BufferedReader reader =
                new BufferedReader(
                    new InputStreamReader(
                        child.getInputStream(),
                        StandardCharsets.UTF_8))) {

                String line;

                while ((line = reader.readLine()) != null) {
                    if (result.length() + line.length() < 8192)
                        result.append(line).append('\n');
                }
            }

            return result.toString() +
                "EXIT_STATUS=" + child.waitFor();
        } finally {
            child.destroy();
        }
    }

    static final class ManagedRuntimeTask
        implements Runnable {

        private final MainActivity activity;
        private final String operation;

        ManagedRuntimeTask(
            MainActivity activity,
            String operation
        ) {
            this.activity = activity;
            this.operation = operation;
        }

        @Override
        public void run() {

            String result;

            try {
                result = RuntimeProcess.execute(
                    activity, operation);
            }
            catch (Throwable ex) {

                result =
                    (operation.startsWith("core:") ?
                        "CORE_RUNTIME_ERROR=" :
                        "EV_APT_RUNTIME_ERROR=") +
                    ex.toString() +
                    (operation.startsWith("core:") ?
                        "\nCORE_HOST_EXECUTION=FAIL" :
                        "\nEV_APT_MANAGED_EXECUTION=FAIL");
            }
            finally {
                RuntimeProcess.release();
            }

            activity.runOnUiThread(
                new ManagedRuntimeReport(
                    activity, result));
        }
    }

    static final class ManagedRuntimeReport
        implements Runnable {

        private final MainActivity activity;
        private final String result;

        ManagedRuntimeReport(
            MainActivity activity,
            String result
        ) {
            this.activity = activity;
            this.result = result;
        }

        @Override
        public void run() {

            if (!activity.isFinishing() &&
                !activity.isDestroyed()) {

                activity.append(result);
            }
        }
    }

    private CoreSession persistentCore;

    private boolean routePersistentCore(String command) {

        CoreSession session = persistentCore;

        if (session != null) {

            if (command.equals("core stop")) {

                session.stop();
                append("CORE_SESSION=STOP_REQUESTED");
                return true;
            }

            if (command.equals("core status")) {

                append("CORE_SESSION=" +
                    (session.ready ?
                        "ACTIVE" : "STARTING"));

                return true;
            }

            if (command.equals("core start")) {
                append("CORE_SESSION_ALREADY_EXISTS");
                return true;
            }

            if (!session.submit(command))
                append("CORE_INPUT_NOT_ACCEPTED");

            return true;
        }

        if (command.equals("core stop") ||
            command.equals("core status")) {

            append("CORE_SESSION=INACTIVE");
            return true;
        }

        if (!command.equals("core start"))
            return false;

        if (!RuntimeProcess.acquire()) {
            append("CORE_RUNTIME_BUSY");
            return true;
        }

        session = new CoreSession(this);

        persistentCore = session;

        append("CORE_SESSION=STARTING");

        try {
            new Thread(
                session,
                "EVIX-persistent-core").start();
        }
        catch (RuntimeException ex) {

            persistentCore = null;
            RuntimeProcess.release();

            append("CORE_SESSION_ERROR=" + ex);
        }

        return true;
    }

    private static final class CoreSession
        implements Runnable {

        private final MainActivity activity;

        private final
            java.util.concurrent.ArrayBlockingQueue<String>
                input =
                    new java.util.concurrent
                        .ArrayBlockingQueue<String>(64);

        private final
            java.util.concurrent.Semaphore
                outputSlots =
                    new java.util.concurrent
                        .Semaphore(8);

        private volatile Process process;
        private volatile Thread writer;

        private volatile boolean stopping;
        volatile boolean ready;

        CoreSession(MainActivity activity) {
            this.activity = activity;
        }

        boolean submit(String command) {

            if (!ready || stopping ||
                command.length() > 8192)
                return false;

            return input.offer(command);
        }

        void stop() {

            stopping = true;
            ready = false;
            input.clear();

            Thread thread = writer;

            if (thread != null)
                thread.interrupt();

            Process current = process;

            if (current != null &&
                current.isAlive()) {

                current.destroyForcibly();
            }
        }

        private void publish(String message)
            throws InterruptedException {

            if (activity.isDestroyed())
                return;

            outputSlots.acquire();

            activity.runOnUiThread(
                new CoreSessionOutput(this, message));
        }

        @Override
        public void run() {

            int code = -1;
            String failure = null;

            try {

                process =
                    RuntimeProcess.startPersistent(
                        activity.getApplicationContext());

                if (stopping) {
                    process.destroyForcibly();
                }
                else {

                    writer = new Thread(
                        new CoreSessionWriter(this),
                        "EVIX-core-input");

                    writer.start();

                    ready = true;

                    publish("CORE_SESSION=ACTIVE");
                    publish("CORE_SESSION_MODE=PERSISTENT");
                    publish("PTY=LAUNCHER_AVAILABLE");
                }

                try (
                    java.io.Reader reader =
                        new java.io.InputStreamReader(
                            process.getInputStream(),
                            java.nio.charset.StandardCharsets.UTF_8)
                ) {

                    char[] buffer = new char[1024];

                    StringBuilder line =
                        new StringBuilder();

                    int count;

                    while ((count =
                        reader.read(buffer)) != -1) {

                        for (int i = 0; i < count; i++) {

                            char ch = buffer[i];

                            if (ch == '\n') {

                                publish(line.toString());
                                line.setLength(0);

                            } else if (ch != '\r') {

                                line.append(ch);

                                if (line.length() >= 4096) {

                                    publish(line.toString());
                                    line.setLength(0);
                                }
                            }
                        }
                    }

                    if (line.length() != 0)
                        publish(line.toString());
                }

                code = process.waitFor();

            }
            catch (Throwable ex) {

                failure = ex.toString();

            }
            finally {

                ready = false;
                stopping = true;

                Thread thread = writer;

                if (thread != null)
                    thread.interrupt();

                Process current = process;

                if (current != null &&
                    current.isAlive()) {

                    current.destroyForcibly();
                }

                if (current != null) {
                    try {
                        current.getOutputStream().close();
                    }
                    catch (java.io.IOException ignored) {
                    }
                }

                RuntimeProcess.release();

                activity.runOnUiThread(
                    new CoreSessionFinished(
                        this, code, failure));
            }
        }
    }

    private static final class CoreSessionWriter
        implements Runnable {

        private final CoreSession session;

        CoreSessionWriter(CoreSession session) {
            this.session = session;
        }

        @Override
        public void run() {

            try (
                java.io.BufferedWriter output =
                    new java.io.BufferedWriter(
                        new java.io.OutputStreamWriter(
                            session.process.getOutputStream(),
                            java.nio.charset.StandardCharsets.UTF_8))
            ) {

                while (!session.stopping) {

                    String command =
                        session.input.take();

                    output.write(command);
                    output.newLine();
                    output.flush();
                }
            }
            catch (InterruptedException ignored) {
            }
            catch (java.io.IOException ex) {

                if (!session.stopping &&
                    session.process.isAlive()) {

                    session.activity.runOnUiThread(
                        new ManagedRuntimeReport(
                            session.activity,
                            "CORE_INPUT_ERROR=" + ex));

                    session.stop();
                }
            }
        }
    }

    private static final class CoreSessionOutput
        implements Runnable {

        private final CoreSession session;
        private final String message;

        CoreSessionOutput(
            CoreSession session,
            String message
        ) {
            this.session = session;
            this.message = message;
        }

        @Override
        public void run() {

            try {

                MainActivity activity =
                    session.activity;

                if (!activity.isDestroyed() &&
                    !activity.isFinishing() &&
                    activity.persistentCore == session) {

                    activity.append(message);
                }
            }
            finally {
                session.outputSlots.release();
            }
        }
    }

    private static final class CoreSessionFinished
        implements Runnable {

        private final CoreSession session;
        private final int code;
        private final String failure;

        CoreSessionFinished(
            CoreSession session,
            int code,
            String failure
        ) {
            this.session = session;
            this.code = code;
            this.failure = failure;
        }

        @Override
        public void run() {

            MainActivity activity =
                session.activity;

            if (activity.persistentCore != session)
                return;

            activity.persistentCore = null;

            if (activity.isDestroyed() ||
                activity.isFinishing())
                return;

            if (failure != null)
                activity.append(
                    "CORE_SESSION_ERROR=" + failure);

            activity.append(
                "CORE_SESSION_EXIT=" + code);

            activity.append("CORE_SESSION=CLOSED");
            activity.append("HOST=READY");
        }
    }


    @Override
    protected void onDestroy() {

        closePresentation();

        if (persistentCore != null)
            persistentCore.stop();

        RuntimeProcess.setClipboardEndpoint(null);

        if (clipboardBridge != null) {
            clipboardBridge.close();
            clipboardBridge = null;
        }

        super.onDestroy();
    }

}
