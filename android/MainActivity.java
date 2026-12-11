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
        subtitle.setText("Micro System | Android Host 007F7");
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
        append("HOST_BUILD=007F7");
        append("HOST_VERSION=0.2.28-host.7");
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
                    "Status and asset inventory are available. " +
                    "Managed execution, editing, signing, " +
                    "installation and removal are not connected.",
                    "apk\n    apk status");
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

        if (command.startsWith("apk ")) {

            append("EV_APT_RUNTIME_NOT_CONNECTED");
            append("Use apk status or man apk.");
            return;
        }

        switch (command) {
            case "help":
                append("help version host verify storage");
                append("import | import list | import verify | import help");
                append("apk [status]");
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
                append("HOST_BUILD=007F7");
                append("HOST_VERSION=0.2.28-host.7");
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
            core.length == 219136 &&
            nativeCode.length == 18328 &&
            coreHash.equals(
                "e4f66792088257be03eb44c9e0637adedf01d995a5d7ff73564ecace208e6940") &&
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
