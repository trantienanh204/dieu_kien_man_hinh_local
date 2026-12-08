(function () {
  "use strict";

  var ws = null;
  var statusData = null;
  var selectedIp = "";
  var mirrorFlip = false;
  var mirrorRot = 0;
  var lastMirrorBlob = null;
  var mirrorEpoch = 0;
  var mirrorFrameSeq = 0;
  var lastDrawnMirrorSeq = 0;
  var clipHistory = [];

  var els = {
    machineInfo: document.getElementById("machineInfo"),
    wsStatusDot: document.getElementById("wsStatusDot"),
    wsStatusText: document.getElementById("wsStatusText"),
    metricFps: document.getElementById("metricFps"),
    metricBw: document.getElementById("metricBw"),
    metricClients: document.getElementById("metricClients"),
    btnToggleHttps: document.getElementById("btnToggleHttps"),
    btnPinDesktop: document.getElementById("btnPinDesktop"),
    btnPauseStream: document.getElementById("btnPauseStream"),
    pinBadge: document.getElementById("pinBadge"),
    qrContainer: document.getElementById("qrContainer"),
    ipSelect: document.getElementById("ipSelect"),
    mobileUrlInput: document.getElementById("mobileUrlInput"),
    btnCopyUrl: document.getElementById("btnCopyUrl"),
    btnRotatePin: document.getElementById("btnRotatePin"),
    chkPinRequired: document.getElementById("chkPinRequired"),
    extendStateBadge: document.getElementById("extendStateBadge"),
    btnModeMirror: document.getElementById("btnModeMirror"),
    btnModeExtend: document.getElementById("btnModeExtend"),
    pinWindowSelect: document.getElementById("pinWindowSelect"),
    btnRefreshWindows: document.getElementById("btnRefreshWindows"),
    btnPinSelectedWin: document.getElementById("btnPinSelectedWin"),
    btnShuttleWin: document.getElementById("btnShuttleWin"),
    btnRescueWins: document.getElementById("btnRescueWins"),
    btnStopExtend: document.getElementById("btnStopExtend"),
    chkFocusWindow: document.getElementById("chkFocusWindow"),
    monitorSelect: document.getElementById("monitorSelect"),
    qualityRange: document.getElementById("qualityRange"),
    qualityVal: document.getElementById("qualityVal"),
    maxWidthSelect: document.getElementById("maxWidthSelect"),
    fpsSelect: document.getElementById("fpsSelect"),
    clientsList: document.getElementById("clientsList"),
    phoneMirrorCanvas: document.getElementById("phoneMirrorCanvas"),
    mirrorEmptyOverlay: document.getElementById("mirrorEmptyOverlay"),
    phoneMirrorDot: document.getElementById("phoneMirrorDot"),
    phoneMirrorLabel: document.getElementById("phoneMirrorLabel"),
    btnMirrorFlip: document.getElementById("btnMirrorFlip"),
    btnMirrorRotate: document.getElementById("btnMirrorRotate"),
    btnOpenStage: document.getElementById("btnOpenStage"),
    btnCopyStudioObs: document.getElementById("btnCopyStudioObs"),
    studioModeSelect: document.getElementById("studioModeSelect"),
    btnSaveReplay30s: document.getElementById("btnSaveReplay30s"),
    chkReplayPrivacy: document.getElementById("chkReplayPrivacy"),
    replayTelemetryPill: document.getElementById("replayTelemetryPill"),
    btnCopyObsStream: document.getElementById("btnCopyObsStream"),
    btnMirrorSnapshot: document.getElementById("btnMirrorSnapshot"),
    btnMirrorFullscreen: document.getElementById("btnMirrorFullscreen"),
    mirrorViewport: document.getElementById("mirrorViewport"),
    receivedList: document.getElementById("receivedList"),
    sharedList: document.getElementById("sharedList"),
    sharedDropzone: document.getElementById("sharedDropzone"),
    sharedFileInput: document.getElementById("sharedFileInput"),
    sharedUploadStatus: document.getElementById("sharedUploadStatus"),
    btnOpenReceived: document.getElementById("btnOpenReceived"),
    btnOpenShared: document.getElementById("btnOpenShared"),
    clipTextarea: document.getElementById("clipTextarea"),
    clipHistory: document.getElementById("clipHistory"),
    btnPushClip: document.getElementById("btnPushClip"),
    btnCopyClipLocal: document.getElementById("btnCopyClipLocal"),
    adbAvailText: document.getElementById("adbAvailText"),
    scrcpyAvailText: document.getElementById("scrcpyAvailText"),
    adbDevicesList: document.getElementById("adbDevicesList"),
    btnRefreshAdb: document.getElementById("btnRefreshAdb"),
    adbWifiIp: document.getElementById("adbWifiIp"),
    btnAdbConnect: document.getElementById("btnAdbConnect"),
    chkScrcpyOff: document.getElementById("chkScrcpyOff"),
    stageAdbDeviceSelect: document.getElementById("stageAdbDeviceSelect"),
    btnStageLaunchScrcpy: document.getElementById("btnStageLaunchScrcpy"),
    btnStageWebStream: document.getElementById("btnStageWebStream"),
    btnStageUsbReverse: document.getElementById("btnStageUsbReverse"),
    btnStageEnableTcpip: document.getElementById("btnStageEnableTcpip"),
    btnToggleMotionCam: document.getElementById("btnToggleMotionCam"),
    btnVirtualDisplayHelp: document.getElementById("btnVirtualDisplayHelp"),
    chkAutoPhotoClip: document.getElementById("chkAutoPhotoClip"),
    teleprompterText: document.getElementById("teleprompterText"),
    teleprompterSpeed: document.getElementById("teleprompterSpeed"),
    btnTeleprompterStart: document.getElementById("btnTeleprompterStart"),
    btnTeleprompterStop: document.getElementById("btnTeleprompterStop"),
    btnStageDisconnectAdb: document.getElementById("btnStageDisconnectAdb"),
    btnToggleWirelessPanel: document.getElementById("btnToggleWirelessPanel"),
    btnStageInstallAdb: document.getElementById("btnStageInstallAdb"),
    btnTabInstallAdb: document.getElementById("btnTabInstallAdb"),
    adbInstallProgressText: document.getElementById("adbInstallProgressText"),
    deskRipple: document.getElementById("deskRipple"),
    adbTextInput: document.getElementById("adbTextInput"),
    btnAdbSendText: document.getElementById("btnAdbSendText"),
    btnAdbOpenUrl: document.getElementById("btnAdbOpenUrl"),
    btnAdbSwipeUp: document.getElementById("btnAdbSwipeUp"),
    btnAdbSwipeDown: document.getElementById("btnAdbSwipeDown"),
    wirelessAdbCard: document.getElementById("wirelessAdbCard"),
    usbDiagWarn: document.getElementById("usbDiagWarn"),
    mdnsDetectedList: document.getElementById("mdnsDetectedList"),
    stagePairHost: document.getElementById("stagePairHost"),
    stagePairCode: document.getElementById("stagePairCode"),
    btnStagePair: document.getElementById("btnStagePair"),
    stageConnectHost: document.getElementById("stageConnectHost"),
    btnStageConnect: document.getElementById("btnStageConnect"),
    btnStageRefreshAdb: document.getElementById("btnStageRefreshAdb"),
    adbFeedbackBanner: document.getElementById("adbFeedbackBanner"),
    batteryMetricPill: document.getElementById("batteryMetricPill"),
    metricBattery: document.getElementById("metricBattery"),
    activeWindowBadge: document.getElementById("activeWindowBadge"),
    deckPreviewGrid: document.getElementById("deckPreviewGrid"),
    btnDeckReset: document.getElementById("btnDeckReset"),
    deckNewIcon: document.getElementById("deckNewIcon"),
    deckNewLabel: document.getElementById("deckNewLabel"),
    deckNewType: document.getElementById("deckNewType"),
    deckNewValue: document.getElementById("deckNewValue"),
    deckNewAccent: document.getElementById("deckNewAccent"),
    btnDeckAdd: document.getElementById("btnDeckAdd"),
    notifBatteryBadge: document.getElementById("notifBatteryBadge"),
    notifsList: document.getElementById("notifsList"),
    btnNotifOpenPhone: document.getElementById("btnNotifOpenPhone"),
    chkKeepAwake: document.getElementById("chkKeepAwake"),
    chkProximityLock: document.getElementById("chkProximityLock"),
    btnEdgeSwitch: document.getElementById("btnEdgeSwitch"),
    edgeSideSelect: document.getElementById("edgeSideSelect"),
    edgeVirtualCursor: document.getElementById("edgeVirtualCursor"),
    btnOcrLaptop: document.getElementById("btnOcrLaptop"),
    btnOcrPhone: document.getElementById("btnOcrPhone"),
    ocrResultText: document.getElementById("ocrResultText"),
    btnOcrCopy: document.getElementById("btnOcrCopy"),
    aiModelSelect: document.getElementById("aiModelSelect"),
    btnAiRefresh: document.getElementById("btnAiRefresh"),
    aiPromptInput: document.getElementById("aiPromptInput"),
    btnAiAsk: document.getElementById("btnAiAsk"),
    aiAnswerText: document.getElementById("aiAnswerText"),
    tunnelStatusLabel: document.getElementById("tunnelStatusLabel"),
    btnTunnelToggle: document.getElementById("btnTunnelToggle"),
    btnPanicReset: document.getElementById("btnPanicReset"),
    powerTimerPill: document.getElementById("powerTimerPill"),
    metricPowerTimer: document.getElementById("metricPowerTimer"),
    btnCancelPowerTimer: document.getElementById("btnCancelPowerTimer"),
    auditLogList: document.getElementById("auditLogList"),
    chkSetStartWithWin: document.getElementById("chkSetStartWithWin"),
    chkSetSilentTray: document.getElementById("chkSetSilentTray"),
    chkSetAutoHttps: document.getElementById("chkSetAutoHttps"),
    numSetHttpPort: document.getElementById("numSetHttpPort"),
    chkSetKeepFixedPin: document.getElementById("chkSetKeepFixedPin"),
    txtSetFixedPin: document.getElementById("txtSetFixedPin"),
    numSetProxDelay: document.getElementById("numSetProxDelay"),
    chkSetReplayEnabled: document.getElementById("chkSetReplayEnabled"),
    selSetReplayMb: document.getElementById("selSetReplayMb"),
    txtSetFilesRoot: document.getElementById("txtSetFilesRoot"),
    setEffectiveDirs: document.getElementById("setEffectiveDirs"),
    btnSaveAppSettings: document.getElementById("btnSaveAppSettings"),
    btnResetAppSettings: document.getElementById("btnResetAppSettings"),
    toastContainer: document.getElementById("toastContainer")
  };

  var adbStatusCache = null;
  var forceShowWireless = false;
  var deckButtons = [];
  var selectedDeckProfile = "Default";
  var qrMode = "control"; // control | view | tunnel

  function toast(msg) {
    var d = document.createElement("div");
    d.className = "toast";
    d.textContent = msg;
    els.toastContainer.appendChild(d);
    setTimeout(function () { d.remove(); }, 3200);
  }

  function formatBytes(n) {
    if (n < 1024) return n + " B";
    if (n < 1048576) return (n / 1024).toFixed(1) + " KB";
    return (n / 1048576).toFixed(2) + " MB";
  }

  function connectWs() {
    var proto = location.protocol === "https:" ? "wss://" : "ws://";
    ws = new WebSocket(proto + location.host + "/ws?role=desktop&device=LaptopStudio");
    ws.binaryType = "arraybuffer";

    ws.onopen = function () {
      els.wsStatusDot.classList.remove("off");
      els.wsStatusText.textContent = "Studio Live";
    };

    ws.onclose = function () {
      els.wsStatusDot.classList.add("off");
      els.wsStatusText.textContent = "Đang kết nối lại...";
      setTimeout(connectWs, 1500);
    };

    ws.onmessage = function (ev) {
      if (typeof ev.data === "string") {
        var msg = JSON.parse(ev.data);
        if (msg.type === "welcome") {
          applyStatus(msg.status);
          if (typeof msg.clipboard === "string") updateClipboardView(msg.clipboard, false);
          if (msg.deckButtons) { deckButtons = msg.deckButtons; renderDeckStudio(); }
          if (msg.activeWindow) updateActiveWindow(msg.activeWindow);
          if (msg.androidBattery || msg.androidNotifications) renderAndroidSync(msg.androidBattery, msg.androidNotifications, []);
          if (msg.audit) renderAuditLog(msg.audit);
        } else if (msg.type === "status") {
          applyStatus(msg.status);
        } else if (msg.type === "telemetry") {
          els.metricFps.textContent = msg.fps || 0;
          els.metricBw.textContent = Math.round((msg.bytesPerSec || 0) / 1024) + " KB/s";
        } else if (msg.type === "studio_mode") {
          if (els.studioModeSelect && msg.mode) els.studioModeSelect.value = msg.mode;
        } else if (msg.type === "replay_saved") {
          toast(msg.ok ? ("🎬 Đã lưu Replay 30s: " + msg.name + " (" + msg.frames + " frames)") : ("⚠️ Lỗi lưu Replay: " + (msg.error || "Rỗng")));
        } else if (msg.type === "extended_notice") {
          if (msg.message) toast(msg.message);
        } else if (msg.type === "clipboard_update") {
          updateClipboardView(msg.text || "", true);
        } else if (msg.type === "files_updated") {
          refreshFiles();
          if (msg.saved) toast("Đã nhận file: " + msg.saved);
        } else if (msg.type === "deck_updated") {
          deckButtons = msg.buttons || [];
          renderDeckStudio();
        } else if (msg.type === "active_app") {
          updateActiveWindow(msg.window);
        } else if (msg.type === "android_sync") {
          renderAndroidSync(msg.battery, msg.notifications, msg.fresh);
        } else if (msg.type === "tunnel_status") {
          if (statusData) statusData.tunnel = msg;
          renderTunnelStatus(msg);
          updateQrAndUrl();
          if (!msg.running && msg.error && msg.message) {
            toast("⚠️ " + msg.message);
          }
        } else if (msg.type === "power_timer") {
          renderPowerTimer(msg);
        } else if (msg.type === "audit_updated") {
          renderAuditLog(msg.entries || []);
        } else if (msg.type === "instant_photo") {
          toast("📸 Ảnh mới từ ĐT (" + (msg.name || "") + ")" + (msg.copiedToClipboard ? " — đã sẵn sàng Ctrl+V trên PC!" : ""));
        } else if (msg.type === "motion_alert") {
          toast("🚨 PHÁT HIỆN CHUYỂN ĐỘNG CAMERA (" + Math.round((msg.score || 0) * 100) + "%) — đã lưu " + (msg.saved || ""));
        } else if (msg.type === "edge_state") {
          renderEdgeState(msg);
        } else if (msg.type === "proximity_warning") {
          toast("🔐 Không thấy điện thoại — PC sẽ tự khóa sau " + (msg.seconds || 15) + " giây!");
        } else if (msg.type === "adb_install") {
          els.adbInstallProgressText.textContent = msg.message || "";
          if (msg.status) renderAdbStatus(msg.status);
          if (!msg.installing && msg.progress === 100) toast("Đã cài xong ADB + scrcpy!");
        } else if (msg.type === "phone_mirror_meta") {
          if (!msg.active) {
            clearPhoneMirrorCanvas("Luồng điện thoại đã dừng");
          } else {
            mirrorEpoch++;
            lastDrawnMirrorSeq = 0;
            els.mirrorEmptyOverlay.style.display = "none";
            els.phoneMirrorDot.classList.remove("off");
            els.phoneMirrorLabel.textContent = "Đang nhận " + (msg.source || "Mirror") + " từ điện thoại";
          }
        }
        return;
      }

      var buf = new Uint8Array(ev.data);
      if (buf.length > 9 && buf[0] === 0x02) {
        renderPhoneMirrorFrame(buf.subarray(9));
      }
    };
  }

  function clearPhoneMirrorCanvas(labelText) {
    mirrorEpoch++;
    lastDrawnMirrorSeq = 0;
    var c = els.phoneMirrorCanvas;
    if (c && c.width > 0 && c.height > 0) {
      c.getContext("2d").clearRect(0, 0, c.width, c.height);
    }
    lastMirrorBlob = null;
    els.mirrorEmptyOverlay.style.display = "flex";
    els.phoneMirrorDot.classList.add("off");
    els.phoneMirrorLabel.textContent = labelText || "Đang chờ luồng hình từ điện thoại...";
  }

  function renderPhoneMirrorFrame(jpegBytes) {
    var frameEpoch = mirrorEpoch;
    var frameSeq = ++mirrorFrameSeq;
    var blob = new Blob([jpegBytes], { type: "image/jpeg" });
    var url = URL.createObjectURL(blob);
    var img = new Image();
    img.onerror = function () {
      URL.revokeObjectURL(url);
    };
    img.onload = function () {
      URL.revokeObjectURL(url);
      if (frameEpoch !== mirrorEpoch || frameSeq <= lastDrawnMirrorSeq) return;
      lastDrawnMirrorSeq = frameSeq;
      var c = els.phoneMirrorCanvas;
      if (c.width !== img.width || c.height !== img.height) {
        c.width = img.width;
        c.height = img.height;
      }
      var ctx = c.getContext("2d");
      ctx.drawImage(img, 0, 0);
      lastMirrorBlob = blob;
      els.mirrorEmptyOverlay.style.display = "none";
      els.phoneMirrorDot.classList.remove("off");
      els.phoneMirrorLabel.textContent = "Live " + img.width + "×" + img.height;
    };
    img.src = url;
  }

  function applyStatus(s) {
    if (!s) return;
    statusData = s;
    els.machineInfo.textContent = s.machineName + " • HTTP :" + s.httpPort + (s.httpsRunning ? " • HTTPS :" + s.httpsPort : "");
    els.pinBadge.textContent = s.pinRequired ? ("PIN: " + (s.pin || "----")) : "PIN: TẮT";
    els.chkPinRequired.checked = !!s.pinRequired;
    els.chkKeepAwake.checked = !!s.keepAwake;
    els.chkProximityLock.checked = !!s.proximityLock;
    if (s.edgeSwitch) {
      els.btnEdgeSwitch.textContent = s.edgeSwitch.enabled ? "🖱️ Xuyên mép: BẬT" : "🖱️ Xuyên mép: Tắt";
      els.btnEdgeSwitch.classList.toggle("btn-accent", !!s.edgeSwitch.enabled);
      els.edgeSideSelect.value = s.edgeSwitch.edge || "right";
    }
    if (s.tunnel) renderTunnelStatus(s.tunnel);
    if (s.powerTimer) renderPowerTimer(s.powerTimer);
    if (els.chkAutoPhotoClip && typeof s.autoPhotoClip === "boolean") els.chkAutoPhotoClip.checked = s.autoPhotoClip;
    if (els.btnToggleMotionCam) {
      els.btnToggleMotionCam.textContent = s.motionAlertEnabled ? "🚨 Chống trộm: BẬT" : "🚨 Chống trộm: Tắt";
      els.btnToggleMotionCam.classList.toggle("btn-accent", !!s.motionAlertEnabled);
    }

    if (s.studioMode && els.studioModeSelect) els.studioModeSelect.value = s.studioMode;
    if (s.extended) applyExtendedStatus(s.extended);
    if (s.appSettings) renderAppSettings(s.appSettings, s.receivedDir, s.sharedDir, s.dataDir);
    if (s.replay) {
      if (els.chkReplayPrivacy) els.chkReplayPrivacy.checked = !!s.replay.privacyPaused;
      if (els.replayTelemetryPill) {
        var rMb = ((s.replay.bufferedBytes || 0) / 1048576).toFixed(1);
        els.replayTelemetryPill.textContent = s.replay.privacyPaused
          ? "🔒 Replay: Riêng tư (đã xóa)"
          : ("⏪ Đệm: " + rMb + " MB (" + (s.replay.bufferedFrames || 0) + "f)");
      }
    }
    if (s.httpsRunning) {
      els.btnToggleHttps.textContent = "⏹ Tắt HTTPS (:" + s.httpsPort + ")";
      els.btnToggleHttps.classList.add("btn-accent");
    } else {
      els.btnToggleHttps.textContent = "🔒 Bật HTTPS LAN";
      els.btnToggleHttps.classList.remove("btn-accent");
    }

    var stream = s.stream || {};
    if (els.chkFocusWindow) els.chkFocusWindow.checked = !!stream.focusWindow;
    els.qualityRange.value = stream.quality || 62;
    els.qualityVal.textContent = (stream.quality || 62) + "%";
    els.maxWidthSelect.value = String(stream.maxWidth || 1280);
    els.fpsSelect.value = String(stream.targetFps || 24);
    els.btnPauseStream.textContent = stream.paused ? "▶ Tiếp tục Stream" : "⏸ Tạm dừng Stream";
    els.metricFps.textContent = stream.actualFps || 0;
    els.metricBw.textContent = Math.round((stream.bytesPerSec || 0) / 1024) + " KB/s";

    // Network options
    var addrs = s.addresses || [];
    if (els.ipSelect.options.length !== addrs.length) {
      els.ipSelect.innerHTML = "";
      addrs.forEach(function (a) {
        var opt = document.createElement("option");
        opt.value = a.Ip;
        opt.textContent = "[" + a.Kind + "] " + a.Ip + " (" + a.Name + ")";
        els.ipSelect.appendChild(opt);
      });
    }
    if (!selectedIp && addrs.length > 0) selectedIp = addrs[0].Ip;
    if (selectedIp) els.ipSelect.value = selectedIp;
    updateQrAndUrl();

    // Monitors
    var mons = s.monitors || [];
    if (els.monitorSelect.options.length !== mons.length) {
      els.monitorSelect.innerHTML = "";
      mons.forEach(function (m) {
        var opt = document.createElement("option");
        opt.value = String(m.Index);
        opt.textContent = (m.IsPrimary ? "★ " : "") + m.Name + " (" + m.Width + "×" + m.Height + ")";
        els.monitorSelect.appendChild(opt);
      });
    }
    els.monitorSelect.value = String(stream.monitorIndex || 0);

    // Clients
    var mobiles = (s.clients || []).filter(function (c) { return c.role === "mobile"; });
    els.metricClients.textContent = String(mobiles.length);
    if (mobiles.length > 0 && mobiles[0].remoteIp) {
      var cleanPhoneIp = mobiles[0].remoteIp.replace("::ffff:", "");
      if (!els.stagePairHost.value) els.stagePairHost.placeholder = cleanPhoneIp + ":Cổng_ghép_đôi";
      if (!els.stageConnectHost.value) els.stageConnectHost.placeholder = cleanPhoneIp + ":Cổng_kết_nối";
    }
    if (mobiles.length === 0) {
      els.clientsList.innerHTML = '<div class="empty-hint">Chưa có điện thoại kết nối. Quét QR ở trên để bắt đầu!</div>';
    } else {
      els.clientsList.innerHTML = "";
      mobiles.forEach(function (c) {
        var row = document.createElement("div");
        row.className = "client-item";
        row.innerHTML = "<div><strong>📱 " + escapeHtml(c.deviceName) + "</strong><div class='file-sub'>" + escapeHtml(c.remoteIp) + "</div></div>" +
          "<div class='row-gap'><span class='mono'>" + (c.framesSent || 0) + "f</span>" +
          "<button class='btn btn-sm btn-ghost' data-kick='" + escapeHtml(c.id) + "' title='Ngắt kết nối thiết bị này'>✕</button></div>";
        row.querySelector("[data-kick]").onclick = function () {
          fetch("/api/clients/disconnect", {
            method: "POST",
            headers: { "Content-Type": "application/json" },
            body: JSON.stringify({ id: c.id })
          }).then(function () { toast("Đã ngắt kết nối " + c.deviceName); });
        };
        els.clientsList.appendChild(row);
      });
    }
  }

  function updateQrAndUrl() {
    if (!statusData) return;
    var url = "";
    if (qrMode === "tunnel") {
      var pub = statusData.tunnel && statusData.tunnel.publicUrl;
      if (pub) {
        url = pub + "/mobile" + (statusData.pin ? ("?pin=" + encodeURIComponent(statusData.pin)) : "");
        els.pinBadge.textContent = "PIN Từ xa: " + (statusData.pin || "----");
      } else if (statusData.tunnel && statusData.tunnel.running) {
        els.mobileUrlInput.value = statusData.tunnel.message || "Đang khởi tạo đường hầm Cloudflare...";
        els.qrContainer.innerHTML = "<div class='empty-hint' style='padding:20px; color:#070B14;'>⏳ Đang xin link từ xa trycloudflare.com...</div>";
        return;
      } else if (statusData.tunnel && statusData.tunnel.error) {
        var errText = statusData.tunnel.message || "Không mở được Cloudflare Tunnel.";
        els.mobileUrlInput.value = errText;
        els.qrContainer.innerHTML = "<div class='empty-hint' style='padding:16px; color:#991B1B; font-size:12px; line-height:1.45;'>⚠️ " + escapeHtml(errText) + "</div>";
        return;
      } else {
        els.mobileUrlInput.value = "Hãy bấm 'Bật Tunnel 4G' ở dưới để lấy link từ xa";
        els.qrContainer.innerHTML = "<div class='empty-hint' style='padding:20px; color:#070B14;'>Chưa bật Cloudflare Tunnel</div>";
        return;
      }
    } else if (qrMode === "usb") {
      var schemeU = statusData.httpsRunning ? "https" : "http";
      var portU = statusData.httpsRunning ? statusData.httpsPort : statusData.httpPort;
      var pinU = statusData.pinRequired && statusData.pin ? ("?pin=" + encodeURIComponent(statusData.pin)) : "";
      url = schemeU + "://127.0.0.1:" + portU + "/mobile" + pinU;
      els.pinBadge.textContent = "USB 1ms • PIN: " + (statusData.pin || "----");
    } else if (qrMode === "view") {
      var ipV = els.ipSelect.value || "127.0.0.1";
      var schemeV = statusData.httpsRunning ? "https" : "http";
      var portV = statusData.httpsRunning ? statusData.httpsPort : statusData.httpPort;
      url = schemeV + "://" + ipV + ":" + portV + "/mobile?mode=view&pin=" + encodeURIComponent(statusData.viewerPin || "");
      els.pinBadge.textContent = "PIN Xem: " + (statusData.viewerPin || "----");
    } else {
      var ip = els.ipSelect.value || "127.0.0.1";
      var useHttps = statusData.httpsRunning;
      var scheme = useHttps ? "https" : "http";
      var port = useHttps ? statusData.httpsPort : statusData.httpPort;
      var pinPart = statusData.pinRequired && statusData.pin ? ("?pin=" + encodeURIComponent(statusData.pin)) : "";
      url = scheme + "://" + ip + ":" + port + "/mobile" + pinPart;
      els.pinBadge.textContent = statusData.pinRequired ? ("PIN: " + (statusData.pin || "----")) : "PIN: TẮT";
    }
    els.mobileUrlInput.value = url;
    if (window.NexQR.renderInto) {
      window.NexQR.renderInto(els.qrContainer, url, 240);
    } else {
      els.qrContainer.innerHTML = window.NexQR.renderSvg(url, 220);
    }
    var modal = document.getElementById("qrModal");
    if (modal && modal.classList.contains("open")) {
      var mBox = document.getElementById("qrModalBox");
      if (window.NexQR.renderInto) window.NexQR.renderInto(mBox, url, 360);
      var mUrl = document.getElementById("qrModalUrl");
      if (mUrl) mUrl.textContent = url + "  •  Bấm ra ngoài để đóng";
    }
  }

  function postSettings(patch) {
    fetch("/api/settings", {
      method: "POST",
      headers: { "Content-Type": "application/json" },
      body: JSON.stringify(patch)
    }).then(function (r) { return r.json(); }).then(applyStatus);
  }

  function refreshFiles() {
    fetch("/api/files").then(function (r) { return r.json(); }).then(function (data) {
      renderFileList(els.receivedList, data.received || [], "received");
      renderFileList(els.sharedList, data.shared || [], "shared");
    });
  }

  function renderFileList(container, items, bucket) {
    if (!items.length) {
      container.innerHTML = '<div class="empty-hint">Chưa có file nào.</div>';
      return;
    }
    container.innerHTML = "";
    items.forEach(function (f) {
      var row = document.createElement("div");
      row.className = "file-row";
      row.innerHTML =
        "<div class='file-meta'><div class='file-name'>" + escapeHtml(f.Name) + "</div>" +
        "<div class='file-sub'>" + formatBytes(f.SizeBytes) + "</div></div>" +
        "<div class='row-gap'>" +
        "<a class='btn btn-sm btn-ghost' href='/api/files/download?bucket=" + bucket + "&name=" + encodeURIComponent(f.Name) + "'>Tải</a>" +
        "<button class='btn btn-sm btn-ghost' data-del='" + escapeHtml(f.Name) + "'>✕</button>" +
        "</div>";
      row.querySelector("[data-del]").onclick = function () {
        fetch("/api/files?bucket=" + bucket + "&name=" + encodeURIComponent(f.Name), { method: "DELETE" })
          .then(refreshFiles);
      };
      container.appendChild(row);
    });
  }

  function makeResumeKey(bucket, file) {
    var raw = bucket + "|" + file.name + "|" + file.size + "|" + (file.lastModified || 0);
    var h = 2166136261;
    for (var i = 0; i < raw.length; i++) {
      h ^= raw.charCodeAt(i);
      h = Math.imul(h, 16777619);
    }
    return "nexlink_up_" + (h >>> 0).toString(16);
  }

  function computeOptionalSha256(file) {
    if (!window.crypto || !window.crypto.subtle || file.size > 128 * 1024 * 1024) {
      return Promise.resolve("");
    }
    return file.arrayBuffer().then(function (buf) {
      return window.crypto.subtle.digest("SHA-256", buf);
    }).then(function (hashBuf) {
      var arr = new Uint8Array(hashBuf);
      var hex = "";
      for (var i = 0; i < arr.length; i++) hex += ("0" + arr[i].toString(16)).slice(-2);
      return hex;
    }).catch(function () { return ""; });
  }

  function uploadFileChunked(bucket, file, onProgress) {
    var CHUNK = 1048576; // 1 MB
    var resumeKey = makeResumeKey(bucket, file);
    var savedId = "";
    var savedTok = "";
    try {
      var stored = JSON.parse(localStorage.getItem(resumeKey) || "null");
      if (stored && stored.id) { savedId = stored.id; savedTok = stored.token || ""; }
    } catch (e) {}
    var id = savedId;
    var tok = savedTok;
    var total = file.size;

    return fetch("/api/files/upload/init", {
      method: "POST",
      headers: { "Content-Type": "application/json" },
      body: JSON.stringify({ bucket: bucket, id: savedId, token: savedTok, name: file.name, totalSize: total })
    }).then(function (r) {
      return r.json().then(function (res) {
        if (!r.ok || !res.ok) throw new Error(res.error || ("HTTP " + r.status));
        id = res.id;
        tok = res.token || "";
        if (res.completed) {
          try { localStorage.removeItem(resumeKey); } catch (e) {}
          if (onProgress) onProgress(total, total);
          return { completed: true, name: res.name || file.name };
        }
        try { localStorage.setItem(resumeKey, JSON.stringify({ id: id, token: tok })); } catch (e) {}
        return { completed: false, offset: res.offset || 0 };
      });
    }).then(function (initInfo) {
      if (initInfo && initInfo.completed) {
        return { ok: true, name: initInfo.name, alreadyCompleted: true };
      }
      var offset = (initInfo && initInfo.offset) || 0;
      var retryCount = 0;
      var MAX_RETRIES = 3;
      function nextChunk() {
        if (onProgress) onProgress(offset, total);
        if (offset >= total) return Promise.resolve();
        var curOffset = offset;
        var end = Math.min(total, curOffset + CHUNK);
        var slice = file.slice(curOffset, end);
        return fetch("/api/files/upload/chunk?bucket=" + encodeURIComponent(bucket) + "&id=" + encodeURIComponent(id) + "&offset=" + curOffset, {
          method: "POST",
          headers: { "X-Upload-Token": tok },
          body: slice
        }).then(function (r) {
          return r.text().then(function (txt) {
            var res;
            try { res = JSON.parse(txt); }
            catch (parseErr) { return { retryNet: true, err: parseErr }; }
            if (r.ok && res && res.ok) {
              retryCount = 0;
              offset = res.offset;
              return { retry: false };
            }
            if (res && typeof res.offset === "number" && res.offset !== curOffset && retryCount < MAX_RETRIES) {
              retryCount++;
              offset = res.offset;
              return { retry: true };
            }
            var e = new Error((res && res.error) || ("Chunk lỗi HTTP " + r.status));
            e.fatal = (r.status >= 400 && r.status < 500) || r.status === 507;
            throw e;
          });
        }).catch(function (err) {
          if (err && err.fatal) throw err;
          return { retryNet: true, err: err };
        }).then(function (stepRes) {
          if (stepRes.retry) return nextChunk();
          if (stepRes.retryNet) {
            if (retryCount >= MAX_RETRIES) throw (stepRes.err || new Error("Mất kết nối khi gửi tệp"));
            retryCount++;
            return fetch("/api/files/upload/status?bucket=" + encodeURIComponent(bucket) + "&id=" + encodeURIComponent(id), {
              headers: { "X-Upload-Token": tok }
            })
              .then(function (sr) { return sr.json(); })
              .then(function (st) {
                if (st && st.exists && typeof st.offset === "number") {
                  if (st.offset > curOffset) retryCount = 0;
                  offset = st.offset;
                }
              }, function () {})
              .then(function () { return new Promise(function (resolve) { setTimeout(resolve, 700); }); })
              .then(nextChunk);
          }
          return nextChunk();
        });
      }
      return nextChunk().then(function () {
        return computeOptionalSha256(file);
      }).then(function (sha256) {
        var compAttempt = 0;
        function sendComplete() {
          return fetch("/api/files/upload/complete", {
            method: "POST",
            headers: { "Content-Type": "application/json", "X-Upload-Token": tok },
            body: JSON.stringify({ bucket: bucket, id: id, token: tok, sha256: sha256 })
          }).then(function (r) {
            return r.text().then(function (txt) {
              var res = JSON.parse(txt);
              if (!r.ok || !res.ok) {
                var fe = new Error((res && res.error) || ("Hoàn tất lỗi HTTP " + r.status));
                fe.fatal = (r.status >= 400 && r.status < 500);
                throw fe;
              }
              try { localStorage.removeItem(resumeKey); } catch (e) {}
              return res;
            });
          }).catch(function (err) {
            if ((!err || !err.fatal) && compAttempt < 2) {
              compAttempt++;
              return new Promise(function (resolve) { setTimeout(resolve, 700); }).then(sendComplete);
            }
            throw err;
          });
        }
        return sendComplete();
      });
    });
  }

  function uploadSharedFiles(fileList) {
    var list = Array.prototype.slice.call(fileList || []);
    if (!list.length) return;
    var seq = Promise.resolve();
    list.forEach(function (file, idx) {
      seq = seq.then(function () {
        if (els.sharedUploadStatus) els.sharedUploadStatus.textContent = "⏳ Đang gửi " + file.name + " (0%)...";
        return uploadFileChunked("shared", file, function (sent, total) {
          var pct = total > 0 ? Math.round((sent / total) * 100) : 100;
          if (els.sharedUploadStatus) {
            els.sharedUploadStatus.textContent = "⏳ [" + (idx + 1) + "/" + list.length + "] " + file.name + ": " + pct + "% (" + formatBytes(sent) + " / " + formatBytes(total) + ")";
          }
        }).then(function (res) {
          if (els.sharedUploadStatus) els.sharedUploadStatus.textContent = "✅ Đã chia sẻ: " + (res.name || file.name);
          toast("Đã chia sẻ: " + (res.name || file.name));
          refreshFiles();
        }).catch(function (err) {
          var msg = (err && err.message) ? err.message : String(err);
          if (els.sharedUploadStatus) els.sharedUploadStatus.textContent = "❌ Thất bại (" + file.name + "): " + msg;
          toast("❌ Gửi file thất bại: " + msg);
        });
      });
    });
  }

  function updateClipboardView(text, recordHistory) {
    els.clipTextarea.value = text;
    if (recordHistory && text && clipHistory[0] !== text) {
      clipHistory.unshift(text);
      if (clipHistory.length > 15) clipHistory.pop();
      els.clipHistory.innerHTML = "";
      clipHistory.forEach(function (item) {
        var div = document.createElement("div");
        div.className = "clip-item";
        div.textContent = item;
        div.onclick = function () {
          els.clipTextarea.value = item;
          if (ws && ws.readyState === 1) ws.send(JSON.stringify({ type: "clipboard_push", text: item }));
          toast("Đã đẩy clipboard sang điện thoại!");
        };
        els.clipHistory.appendChild(div);
      });
    }
  }

  function refreshAdb() {
    fetch("/api/adb/status").then(function (r) { return r.json(); }).then(renderAdbStatus);
  }

  function renderAdbStatus(st) {
    adbStatusCache = st;
    els.adbAvailText.textContent = st.AdbAvailable ? ("✓ Sẵn sàng (" + st.AdbPath + ")") : "✕ Chưa thấy adb.exe";
    els.scrcpyAvailText.textContent = st.ScrcpyAvailable ? ("✓ Sẵn sàng (" + st.ScrcpyPath + ")") : "✕ Chưa thấy scrcpy.exe";

    var needInstall = !st.AdbAvailable || !st.ScrcpyAvailable;
    els.btnStageInstallAdb.style.display = needInstall ? "inline-block" : "none";
    els.btnTabInstallAdb.style.display = needInstall ? "inline-block" : "none";
    els.btnStageInstallAdb.disabled = !!st.Installing;
    els.btnTabInstallAdb.disabled = !!st.Installing;
    if (st.Installing) {
      els.adbInstallProgressText.textContent = st.LastMessage || ("Đang cài đặt " + (st.InstallProgress || 0) + "%...");
    } else if (st.LastMessage && needInstall) {
      els.adbInstallProgressText.textContent = st.LastMessage;
    } else if (!needInstall) {
      els.adbInstallProgressText.textContent = "";
    }

    var devs = st.Devices || [];
    var prevSerial = els.stageAdbDeviceSelect.value;
    els.stageAdbDeviceSelect.innerHTML = "";

    // Show wireless pairing/connect helper card when ADB is installed & (no device connected or user toggled it)
    els.wirelessAdbCard.style.display = (st.AdbAvailable && (devs.length === 0 || forceShowWireless)) ? "flex" : "none";
    els.btnToggleWirelessPanel.style.display = (st.AdbAvailable && devs.length > 0) ? "inline-block" : "none";
    els.btnToggleWirelessPanel.textContent = forceShowWireless ? "▴ Ẩn thêm máy" : "➕ Máy khác";
    if (st.UsbDiagnostic) {
      els.usbDiagWarn.style.display = "block";
      els.usbDiagWarn.innerHTML =
        "<div>⚠️ " + escapeHtml(st.UsbDiagnostic) + "</div>" +
        "<div style='margin-top:6px; display:flex; gap:8px; flex-wrap:wrap; align-items:center;'>" +
        "<button class='btn btn-sm btn-accent' id='btnOpenUsbDriverTools'>🔧 Mở Windows Optional Drivers &amp; Device Manager</button>" +
        "<span class='file-sub'>Trên Xiaomi/Redmi: bật đủ cả 2 mục <b>USB debugging</b> + <b>USB debugging (Security settings)</b> và chọn chế độ USB <b>Truyền tệp (MTP)</b>.</span>" +
        "</div>";
      var drvBtn = document.getElementById("btnOpenUsbDriverTools");
      if (drvBtn) {
        drvBtn.onclick = function () {
          fetch("/api/adb/open-driver-tools", { method: "POST" });
          toast("Đã mở Windows Optional Updates & Device Manager để cài Android ADB Driver!");
        };
      }
    } else {
      els.usbDiagWarn.style.display = "none";
    }

    var mdns = st.MdnsServices || [];
    var gws = st.HotspotGateways || [];
    els.mdnsDetectedList.innerHTML = "";
    gws.forEach(function (gw) {
      var gwTarget = gw + ":5555";
      var gChip = document.createElement("button");
      gChip.className = "mdns-chip";
      gChip.title = "Nếu ĐT đang phát Wi-Fi Hotspot cho Laptop (sau khi đã bật cổng 5555 bằng USB), bấm để nối ngay";
      gChip.textContent = "📡 Hotspot/Gateway: " + gwTarget;
      gChip.onclick = function () {
        els.stageConnectHost.value = gwTarget;
        connectWirelessAndShow(gwTarget);
      };
      els.mdnsDetectedList.appendChild(gChip);
    });
    mdns.forEach(function (svc) {
      var chip = document.createElement("button");
      chip.className = "mdns-chip";
      chip.textContent = (svc.IsPairing ? "🔗 Pair: " : "⚡ Kết nối ngay: ") + svc.HostPort;
      chip.onclick = function () {
        if (svc.IsPairing) {
          els.stagePairHost.value = svc.HostPort;
          els.stagePairCode.focus();
        } else {
          els.stageConnectHost.value = svc.HostPort;
          connectWirelessAndShow(svc.HostPort);
        }
      };
      els.mdnsDetectedList.appendChild(chip);
    });

    if (!devs.length) {
      var emptyOpt = document.createElement("option");
      emptyOpt.value = "";
      emptyOpt.textContent = needInstall ? "Chưa cài ADB/scrcpy" : "Chưa có Android cắm USB/Wi-Fi";
      els.stageAdbDeviceSelect.appendChild(emptyOpt);
      els.btnStageLaunchScrcpy.style.display = "none";
      els.btnStageWebStream.style.display = "none";
      if (els.btnStageEnableTcpip) els.btnStageEnableTcpip.style.display = "none";
      if (els.btnStageUsbReverse) els.btnStageUsbReverse.style.display = "none";
      els.btnStageDisconnectAdb.style.display = "none";
      els.adbDevicesList.innerHTML = '<div class="empty-hint">Chưa có thiết bị Android nào đang bật USB Debugging.</div>';
      return;
    }

    devs.forEach(function (d) {
      var opt = document.createElement("option");
      opt.value = d.Serial;
      opt.textContent = "📱 " + d.Model + " (" + d.Transport + " • " + d.ScreenWidth + "×" + d.ScreenHeight + ")";
      els.stageAdbDeviceSelect.appendChild(opt);
    });
    if (prevSerial) els.stageAdbDeviceSelect.value = prevSerial;

    els.btnStageLaunchScrcpy.style.display = st.ScrcpyAvailable ? "inline-block" : "none";
    els.btnStageWebStream.style.display = st.AdbAvailable ? "inline-block" : "none";
    if (els.btnStageEnableTcpip) {
      var hasUsb = devs.some(function (x) { return x.Transport === "USB"; });
      els.btnStageEnableTcpip.style.display = hasUsb ? "inline-block" : "none";
      if (els.btnStageUsbReverse) els.btnStageUsbReverse.style.display = hasUsb ? "inline-block" : "none";
    }
    els.btnStageDisconnectAdb.style.display = "inline-block";
    els.btnStageLaunchScrcpy.textContent = st.MirrorRunning ? "⏹ Đóng cửa sổ 60fps" : "🚀 Mở cửa sổ 60fps";
    els.btnStageLaunchScrcpy.classList.toggle("btn-accent", !!st.MirrorRunning);
    els.btnStageWebStream.textContent = st.WebStreamRunning ? "⏹ Dừng chiếu Web" : "📺 Chiếu & Chạm tại đây";

    els.adbDevicesList.innerHTML = "";
    devs.forEach(function (d) {
      var row = document.createElement("div");
      row.className = "file-row";
      row.innerHTML =
        "<div><strong>" + escapeHtml(d.Model) + "</strong> <span class='pin-badge'>" + escapeHtml(d.Transport) + "</span>" +
        "<div class='file-sub mono'>" + escapeHtml(d.Serial) + " • " + escapeHtml(d.State) + "</div></div>" +
        "<div class='row-gap'>" +
        "<button class='btn btn-sm btn-ghost' data-wifi>Bật Wi-Fi 5555</button>" +
        "<button class='btn btn-sm " + (st.MirrorRunning ? "btn-accent" : "btn-primary") + "' data-mirror>" + (st.MirrorRunning ? "⏹ Đóng 60fps" : "▶ Mirror 60fps") + "</button>" +
        "</div>";
      row.querySelector("[data-wifi]").onclick = function () {
        fetch("/api/adb/tcpip", {
          method: "POST",
          headers: { "Content-Type": "application/json" },
          body: JSON.stringify({ serial: d.Serial })
        }).then(function (r) { return r.json(); }).then(function (res) {
          toast(res.message || "Đã gửi lệnh tcpip 5555");
        });
      };
      row.querySelector("[data-mirror]").onclick = function () {
        if (st.MirrorRunning) {
          fetch("/api/adb/scrcpy-stop", { method: "POST" })
            .then(function (r) { return r.json(); })
            .then(function (res) {
              if (res.status) renderAdbStatus(res.status);
              toast("Đã đóng cửa sổ Android 60fps!");
            });
          return;
        }
        fetch("/api/adb/launch", {
          method: "POST",
          headers: { "Content-Type": "application/json" },
          body: JSON.stringify({ serial: d.Serial, maxSize: 1280, maxFps: 60, turnScreenOff: els.chkScrcpyOff.checked })
        }).then(function (r) { return r.json(); }).then(function (res) {
          if (res.status) renderAdbStatus(res.status);
          toast(res.ok ? "Đang mở cửa sổ Android 60fps!" : (res.status && res.status.LastMessage || "Lỗi scrcpy"));
        });
      };
      els.adbDevicesList.appendChild(row);
    });
  }

  function escapeHtml(s) {
    return String(s || "").replace(/[&<>"']/g, function (c) {
      return { "&": "&amp;", "<": "&lt;", ">": "&gt;", '"': "&quot;", "'": "&#39;" }[c];
    });
  }

  // Bind UI events
  els.ipSelect.onchange = function () { selectedIp = els.ipSelect.value; updateQrAndUrl(); };
  els.btnCopyUrl.onclick = function () {
    navigator.clipboard && navigator.clipboard.writeText(els.mobileUrlInput.value);
    toast("Đã copy link kết nối điện thoại!");
  };
  els.qrContainer.onclick = function () {
    var url = els.mobileUrlInput.value || "";
    if (!/^https?:\/\//i.test(url)) return;
    var modal = document.getElementById("qrModal");
    var mBox = document.getElementById("qrModalBox");
    var mUrl = document.getElementById("qrModalUrl");
    if (!modal || !mBox) return;
    if (window.NexQR.renderInto) window.NexQR.renderInto(mBox, url, 360);
    else mBox.innerHTML = window.NexQR.renderSvg(url, 340);
    if (mUrl) mUrl.textContent = url + "  •  Bấm ra ngoài để đóng";
    modal.classList.add("open");
  };
  var qrModalEl = document.getElementById("qrModal");
  if (qrModalEl) {
    qrModalEl.onclick = function () { qrModalEl.classList.remove("open"); };
  }

  els.btnRotatePin.onclick = function () {
    fetch("/api/pin/rotate", { method: "POST" }).then(function () {
      toast("Đã tạo mã PIN mới!");
    });
  };
  els.chkPinRequired.onchange = function () { postSettings({ pinRequired: els.chkPinRequired.checked }); };
  els.monitorSelect.onchange = function () { postSettings({ monitorIndex: Number(els.monitorSelect.value) }); };
  els.qualityRange.oninput = function () { els.qualityVal.textContent = els.qualityRange.value + "%"; };
  els.qualityRange.onchange = function () { postSettings({ quality: Number(els.qualityRange.value) }); };
  els.maxWidthSelect.onchange = function () { postSettings({ maxWidth: Number(els.maxWidthSelect.value) }); };
  els.fpsSelect.onchange = function () { postSettings({ targetFps: Number(els.fpsSelect.value) }); };
  els.btnPauseStream.onclick = function () {
    var paused = statusData && statusData.stream ? !statusData.stream.paused : true;
    postSettings({ paused: paused });
  };
  els.btnPinDesktop.onclick = function () {
    fetch("/api/shortcut/desktop", { method: "POST" })
      .then(function (r) { return r.json(); })
      .then(function (res) {
        toast(res.ok ? "Đã tạo Shortcut ngoài Desktop!" : ("Lỗi: " + (res.error || "Không tạo được")));
      });
  };
  if (els.chkFocusWindow) {
    els.chkFocusWindow.onchange = function () { postSettings({ focusWindow: els.chkFocusWindow.checked }); };
  }
  els.btnToggleHttps.onclick = function () {
    if (statusData && statusData.httpsRunning) {
      fetch("/api/https/disable", { method: "POST" }).then(function (r) { return r.json(); }).then(function (res) {
        toast(res.ok ? "Đã tắt HTTPS LAN." : "Không thể tắt HTTPS.");
        fetch("/api/info").then(function (r) { return r.json(); }).then(applyStatus);
      });
      return;
    }
    toast("Đang khởi tạo chứng chỉ SSL nội bộ...");
    fetch("/api/https/enable", { method: "POST" }).then(function (r) { return r.json(); }).then(function (res) {
      if (res.ok) {
        toast("HTTPS LAN đã bật ở port " + res.httpsPort + "! Quét lại QR để dùng Camera/Screen trên ĐT.");
        fetch("/api/info").then(function (r) { return r.json(); }).then(applyStatus);
      } else {
        toast("Không thể bật HTTPS: " + (res.error || "Unknown"));
      }
    });
  };

  document.querySelectorAll("[data-preset]").forEach(function (btn) {
    btn.onclick = function () {
      document.querySelectorAll("[data-preset]").forEach(function (b) { b.classList.remove("active"); });
      btn.classList.add("active");
      var p = btn.getAttribute("data-preset");
      if (p === "smooth") postSettings({ quality: 58, maxWidth: 1280, targetFps: 45 });
      else if (p === "sharp") postSettings({ quality: 86, maxWidth: 1920, targetFps: 30 });
      else postSettings({ quality: 76, maxWidth: 1920, targetFps: 30 });
    };
  });

  document.querySelectorAll(".tab-btn").forEach(function (btn) {
    btn.onclick = function () {
      document.querySelectorAll(".tab-btn").forEach(function (b) { b.classList.remove("active"); });
      document.querySelectorAll(".tab-panel").forEach(function (p) { p.classList.remove("active"); });
      btn.classList.add("active");
      document.getElementById("tab-" + btn.getAttribute("data-tab")).classList.add("active");
      if (btn.getAttribute("data-tab") === "files") refreshFiles();
      if (btn.getAttribute("data-tab") === "adb") refreshAdb();
      if (btn.getAttribute("data-tab") === "settings") loadAppSettings();
    };
  });

  function updateMirrorTransform() {
    els.phoneMirrorCanvas.style.transform = (mirrorFlip ? "scaleX(-1) " : "") + "rotate(" + mirrorRot + "deg)";
  }
  els.btnMirrorFlip.onclick = function () { mirrorFlip = !mirrorFlip; updateMirrorTransform(); };
  els.btnMirrorRotate.onclick = function () { mirrorRot = (mirrorRot + 90) % 360; updateMirrorTransform(); };
  if (els.btnOpenStage) {
    els.btnOpenStage.onclick = function () {
      var port = (statusData && statusData.httpPort) ? statusData.httpPort : (location.port || 9876);
      window.open("http://127.0.0.1:" + port + "/stage", "_blank", "width=1280,height=720");
    };
  }
  if (els.btnCopyStudioObs) {
    els.btnCopyStudioObs.onclick = function () {
      var port = (statusData && statusData.httpPort) ? statusData.httpPort : (location.port || 9876);
      var url = "http://127.0.0.1:" + port + "/stream/studio.mjpeg";
      if (navigator.clipboard) navigator.clipboard.writeText(url);
      toast("🎥 Đã copy link OBS Studio 2 góc quay: " + url);
    };
  }
  if (els.studioModeSelect) {
    els.studioModeSelect.onchange = function () {
      fetch("/api/studio/mode", {
        method: "POST",
        headers: { "Content-Type": "application/json" },
        body: JSON.stringify({ mode: els.studioModeSelect.value })
      });
    };
  }
  if (els.btnSaveReplay30s) {
    els.btnSaveReplay30s.onclick = function () {
      fetch("/api/replay/save", { method: "POST" })
        .then(function (r) { return r.json().then(function (res) { return { ok: r.ok && res.ok, res: res }; }); })
        .then(function (o) {
          if (o.ok) {
            toast("🎬 Đã lưu Replay 30s: " + o.res.name + " (" + o.res.frames + " frames)");
            refreshFiles();
          } else {
            toast("⚠️ " + ((o.res && o.res.error) || "Chưa có khung hình trong buffer."));
          }
        });
    };
  }
  if (els.chkReplayPrivacy) {
    els.chkReplayPrivacy.onchange = function () {
      fetch("/api/replay/config", {
        method: "POST",
        headers: { "Content-Type": "application/json" },
        body: JSON.stringify({ privacyPaused: els.chkReplayPrivacy.checked })
      }).then(function () {
        toast(els.chkReplayPrivacy.checked ? "🔒 Đã bật Chế độ Riêng tư & xóa buffer 30s!" : "⏪ Đã bật lại Replay Buffer.");
        fetch("/api/info").then(function (r) { return r.json(); }).then(applyStatus);
      });
    };
  }
  els.btnCopyObsStream.onclick = function () {
    var port = (statusData && statusData.httpPort) ? statusData.httpPort : (location.port || 9876);
    var url = "http://127.0.0.1:" + port + "/stream/phone.mjpeg";
    if (navigator.clipboard) navigator.clipboard.writeText(url);
    toast("Đã copy link MJPEG cho OBS Studio: " + url);
  };
  els.btnMirrorFullscreen.onclick = function () {
    if (els.mirrorViewport.requestFullscreen) els.mirrorViewport.requestFullscreen();
  };
  els.btnMirrorSnapshot.onclick = function () {
    if (!lastMirrorBlob) { toast("Chưa có khung hình điện thoại để chụp."); return; }
    fetch("/api/snapshot", { method: "POST", body: lastMirrorBlob })
      .then(function (r) {
        return r.text().then(function (txt) {
          var res = null;
          try { res = JSON.parse(txt); } catch (e) {}
          if (!r.ok || !res || !res.ok) {
            var errMsg = (res && res.error) || ("HTTP " + r.status);
            throw new Error(errMsg);
          }
          toast("Đã lưu ảnh chụp vào ReceivedFiles: " + res.name);
        });
      })
      .catch(function (err) {
        toast("Chụp ảnh thất bại: " + (err && err.message ? err.message : "Mất kết nối máy chủ"));
      });
  };

  els.sharedDropzone.onclick = function () { els.sharedFileInput.click(); };
  els.sharedFileInput.onchange = function () { uploadSharedFiles(els.sharedFileInput.files); };
  els.sharedDropzone.ondragover = function (e) { e.preventDefault(); els.sharedDropzone.classList.add("dragover"); };
  els.sharedDropzone.ondragleave = function () { els.sharedDropzone.classList.remove("dragover"); };
  els.sharedDropzone.ondrop = function (e) {
    e.preventDefault();
    els.sharedDropzone.classList.remove("dragover");
    uploadSharedFiles(e.dataTransfer.files);
  };
  els.btnOpenReceived.onclick = function () { fetch("/api/open-folder?bucket=received", { method: "POST" }); };
  els.btnOpenShared.onclick = function () { fetch("/api/open-folder?bucket=shared", { method: "POST" }); };

  els.btnPushClip.onclick = function () {
    if (ws && ws.readyState === 1) {
      ws.send(JSON.stringify({ type: "clipboard_push", text: els.clipTextarea.value }));
      toast("Đã đẩy clipboard sang điện thoại!");
    }
  };
  els.btnCopyClipLocal.onclick = function () {
    navigator.clipboard && navigator.clipboard.writeText(els.clipTextarea.value);
    toast("Đã copy!");
  };

  function showAdbFeedback(ok, text) {
    els.adbFeedbackBanner.style.display = text ? "block" : "none";
    els.adbFeedbackBanner.className = "adb-feedback " + (ok ? "ok" : "err");
    els.adbFeedbackBanner.textContent = text || "";
  }

  function connectWirelessAndShow(hostVal) {
    if (!hostVal || !hostVal.trim()) {
      showAdbFeedback(false, "Hãy nhập IP:Cổng kết nối hiển thị ở mục Gỡ lỗi không dây trên điện thoại.");
      return;
    }
    showAdbFeedback(true, "Đang kết nối tới " + hostVal.trim() + "...");
    fetch("/api/adb/connect", {
      method: "POST",
      headers: { "Content-Type": "application/json" },
      body: JSON.stringify({ host: hostVal.trim() })
    })
      .then(function (r) { return r.json().then(function (d) { return { statusCode: r.status, data: d }; }); })
      .then(function (wrap) {
        var res = wrap.data || {};
        if (wrap.statusCode !== 200) {
          var errMsg = res.error || "Chỉ hỗ trợ điều khiển ADB từ Dashboard trên Laptop (127.0.0.1).";
          showAdbFeedback(false, "✕ " + errMsg);
          toast(errMsg);
          return;
        }
        if (res.status) renderAdbStatus(res.status);
        var devs = (res.status && res.status.Devices) ? res.status.Devices : [];
        if (res.ok && devs.length > 0) {
          showAdbFeedback(true, "✓ " + (res.message || "Kết nối thành công!") + " Đang mở màn hình điện thoại...");
          toast("✓ Đã kết nối! Đang chiếu màn hình ĐT lên Stage...");
          var targetSerial = devs[0].Serial;
          fetch("/api/adb/web-stream", {
            method: "POST",
            headers: { "Content-Type": "application/json" },
            body: JSON.stringify({ active: true, serial: targetSerial })
          }).then(function (r2) { return r2.json(); }).then(function (r2d) {
            if (r2d.status) renderAdbStatus(r2d.status);
          });
        } else {
          var failTxt = res.message || "Không kết nối được. Hãy kiểm tra lại số cổng trên màn hình Gỡ lỗi không dây (cổng sẽ đổi mỗi lần bật lại).";
          showAdbFeedback(false, "✕ " + failTxt);
          toast(failTxt);
        }
      })
      .catch(function (e) {
        showAdbFeedback(false, "✕ Lỗi kết nối API: " + e.message);
      });
  }

  els.btnRefreshAdb.onclick = refreshAdb;
  els.btnStageRefreshAdb.onclick = refreshAdb;
  els.btnStagePair.onclick = function () {
    var host = els.stagePairHost.value.trim();
    var code = els.stagePairCode.value.trim();
    showAdbFeedback(true, "Đang ghép đôi với " + host + "...");
    fetch("/api/adb/pair", {
      method: "POST",
      headers: { "Content-Type": "application/json" },
      body: JSON.stringify({ host: host, code: code })
    })
      .then(function (r) { return r.json().then(function (d) { return { statusCode: r.status, data: d }; }); })
      .then(function (wrap) {
        var res = wrap.data || {};
        if (wrap.statusCode !== 200) {
          showAdbFeedback(false, "✕ " + (res.error || "Lỗi xác thực"));
          return;
        }
        if (res.status) renderAdbStatus(res.status);
        if (res.ok) {
          showAdbFeedback(true, "✓ " + res.message + " — Bây giờ hãy kiểm tra IP:Cổng ở bước 2 rồi bấm '⚡ Kết nối'!");
          toast("✓ Ghép đôi thành công! Đang quét cổng kết nối...");
          setTimeout(function () {
            fetch("/api/adb/status").then(function (r) { return r.json(); }).then(function (st) {
              renderAdbStatus(st);
              var devs = st.Devices || [];
              if (devs.length > 0 && !st.WebStreamRunning) {
                fetch("/api/adb/web-stream", {
                  method: "POST",
                  headers: { "Content-Type": "application/json" },
                  body: JSON.stringify({ active: true, serial: devs[0].Serial })
                });
              }
            });
          }, 900);
        } else {
          showAdbFeedback(false, "✕ Ghép đôi thất bại: " + (res.message || "Sai mã 6 số hoặc cổng ghép đôi đã hết hạn."));
          toast("Ghép đôi thất bại!");
        }
      });
  };
  els.btnStageConnect.onclick = function () {
    connectWirelessAndShow(els.stageConnectHost.value);
  };
  els.btnAdbConnect.onclick = function () {
    connectWirelessAndShow(els.adbWifiIp.value);
  };

  function sendAdbInput(payload) {
    payload.serial = els.stageAdbDeviceSelect.value || "";
    if (!adbStatusCache || !adbStatusCache.AdbAvailable) {
      toast("Hãy cài ADB + scrcpy và cắm điện thoại Android (USB Debugging) để điều khiển!");
      return;
    }
    if (!adbStatusCache.Devices || !adbStatusCache.Devices.length) {
      toast("Chưa thấy điện thoại Android kết nối ADB.");
      return;
    }
    if (ws && ws.readyState === 1) {
      payload.type = "adb_input";
      ws.send(JSON.stringify(payload));
    } else {
      fetch("/api/adb/input", {
        method: "POST",
        headers: { "Content-Type": "application/json" },
        body: JSON.stringify(payload)
      });
    }
  }

  function triggerInstallAdb() {
    toast("Đang bắt đầu tải ADB + scrcpy chính chủ từ GitHub...");
    fetch("/api/adb/install", { method: "POST" })
      .then(function (r) { return r.json(); })
      .then(function (res) {
        if (res.status) renderAdbStatus(res.status);
      });
  }

  els.btnStageInstallAdb.onclick = triggerInstallAdb;
  els.btnTabInstallAdb.onclick = triggerInstallAdb;

  els.btnStageLaunchScrcpy.onclick = function () {
    if (adbStatusCache && adbStatusCache.MirrorRunning) {
      fetch("/api/adb/scrcpy-stop", { method: "POST" })
        .then(function (r) { return r.json(); })
        .then(function (res) {
          if (res.status) renderAdbStatus(res.status);
          toast("Đã đóng cửa sổ điều khiển 60fps!");
        });
      return;
    }
    var serial = els.stageAdbDeviceSelect.value || "";
    fetch("/api/adb/launch", {
      method: "POST",
      headers: { "Content-Type": "application/json" },
      body: JSON.stringify({ serial: serial, maxSize: 1280, maxFps: 60, turnScreenOff: els.chkScrcpyOff.checked })
    }).then(function (r) { return r.json(); }).then(function (res) {
      if (res.status) renderAdbStatus(res.status);
      toast(res.ok ? "Đã mở cửa sổ điều khiển Android 60fps!" : (res.status && res.status.LastMessage || "Lỗi mở scrcpy"));
    });
  };

  els.btnStageWebStream.onclick = function () {
    var nextActive = !(adbStatusCache && adbStatusCache.WebStreamRunning);
    fetch("/api/adb/web-stream", {
      method: "POST",
      headers: { "Content-Type": "application/json" },
      body: JSON.stringify({ active: nextActive, serial: els.stageAdbDeviceSelect.value || "" })
    }).then(function (r) { return r.json(); }).then(function (res) {
      if (res.status) renderAdbStatus(res.status);
      if (!nextActive) {
        clearPhoneMirrorCanvas("Đã dừng chiếu màn hình ĐT");
      }
      toast(nextActive ? "Đang chiếu màn hình Android lên Stage..." : "Đã dừng chiếu Web ADB.");
    });
  };

  if (els.btnStageUsbReverse) {
    els.btnStageUsbReverse.onclick = function () {
      var serial = els.stageAdbDeviceSelect.value || "";
      fetch("/api/adb/usb-reverse", {
        method: "POST",
        headers: { "Content-Type": "application/json" },
        body: JSON.stringify({ serial: serial })
      }).then(function (r) { return r.json(); }).then(function (res) {
        if (res.status) renderAdbStatus(res.status);
        toast(res.message || "Đã kích hoạt cầu nối USB 1ms!");
        if (res.ok) {
          qrMode = "usb";
          document.querySelectorAll("[data-qrmode]").forEach(function (x) { x.classList.toggle("active", x.getAttribute("data-qrmode") === "usb"); });
          updateQrAndUrl();
        }
      });
    };
  }

  if (els.btnVirtualDisplayHelp) {
    els.btnVirtualDisplayHelp.onclick = function () {
      fetch("/api/display/settings", { method: "POST" });
      toast("Đã mở Display Settings Windows — nếu dùng màn hình ảo VDD (Parsec/IddSample), chọn Extend rồi đổi Màn hình #2 ở ô bên dưới!");
    };
  }

  if (els.btnToggleMotionCam) {
    els.btnToggleMotionCam.onclick = function () {
      fetch("/api/cam/motion", {
        method: "POST",
        headers: { "Content-Type": "application/json" },
        body: JSON.stringify({})
      }).then(function (r) { return r.json(); }).then(function (res) {
        toast(res.enabled ? "🚨 Đã BẬT chế độ Camera Chống trộm (trên tab Chiếu ĐT → PC)!" : "Đã tắt chế độ Chống trộm.");
      });
    };
  }

  if (els.chkAutoPhotoClip) {
    els.chkAutoPhotoClip.onchange = function () {
      fetch("/api/adb/photo-sync", {
        method: "POST",
        headers: { "Content-Type": "application/json" },
        body: JSON.stringify({ enabled: els.chkAutoPhotoClip.checked })
      }).then(function () {
        toast(els.chkAutoPhotoClip.checked ? "📸 Đã bật: Chụp ảnh ĐT → Tự copy vào Clipboard PC!" : "Đã tắt tự đồng bộ ảnh chụp ĐT.");
      });
    };
  }

  function sendTeleprompter(running) {
    fetch("/api/teleprompter", {
      method: "POST",
      headers: { "Content-Type": "application/json" },
      body: JSON.stringify({
        text: (els.teleprompterText && els.teleprompterText.value) || "",
        speed: Number((els.teleprompterSpeed && els.teleprompterSpeed.value) || 40),
        running: !!running
      })
    }).then(function () {
      toast(running ? "📜 Đang chạy Máy Nhắc Chữ lên Điện thoại!" : "Đã dừng Máy Nhắc Chữ.");
    });
  }
  if (els.btnTeleprompterStart) els.btnTeleprompterStart.onclick = function () { sendTeleprompter(true); };
  if (els.btnTeleprompterStop) els.btnTeleprompterStop.onclick = function () { sendTeleprompter(false); };

  if (els.btnStageEnableTcpip) {
    els.btnStageEnableTcpip.onclick = function () {
      var serial = els.stageAdbDeviceSelect.value || "";
      fetch("/api/adb/tcpip", {
        method: "POST",
        headers: { "Content-Type": "application/json" },
        body: JSON.stringify({ serial: serial })
      }).then(function (r) { return r.json(); }).then(function (res) {
        if (res.status) renderAdbStatus(res.status);
        toast(res.message || "Đã mở cổng ADB 5555 cho Hotspot/Wi-Fi!");
      });
    };
  }

  els.btnStageDisconnectAdb.onclick = function () {
    var serial = els.stageAdbDeviceSelect.value || "";
    forceShowWireless = false;
    fetch("/api/adb/disconnect", {
      method: "POST",
      headers: { "Content-Type": "application/json" },
      body: JSON.stringify({ serial: serial })
    }).then(function (r) { return r.json(); }).then(function (res) {
      clearPhoneMirrorCanvas("Đã thoát chế độ điều khiển điện thoại");
      if (res.status) renderAdbStatus(res.status);
      toast(res.message || "Đã ngắt kết nối thiết bị!");
    });
  };

  els.btnToggleWirelessPanel.onclick = function () {
    forceShowWireless = !forceShowWireless;
    if (adbStatusCache) renderAdbStatus(adbStatusCache);
  };

  // Interactive Tap & Swipe directly on Phone Mirror Canvas
  (function setupPhoneCanvasControl() {
    var downPos = null;
    var downPx = null;

    function normCanvasPos(clientX, clientY) {
      var rect = els.phoneMirrorCanvas.getBoundingClientRect();
      if (!rect.width || !rect.height) return null;
      return {
        x: Math.max(0, Math.min(1, (clientX - rect.left) / rect.width)),
        y: Math.max(0, Math.min(1, (clientY - rect.top) / rect.height))
      };
    }

    function showDeskRipple(clientX, clientY) {
      var vRect = els.mirrorViewport.getBoundingClientRect();
      els.deskRipple.style.left = (clientX - vRect.left) + "px";
      els.deskRipple.style.top = (clientY - vRect.top) + "px";
      els.deskRipple.classList.add("show");
      setTimeout(function () { els.deskRipple.classList.remove("show"); }, 250);
    }

    els.phoneMirrorCanvas.addEventListener("mousedown", function (e) {
      downPos = normCanvasPos(e.clientX, e.clientY);
      downPx = { x: e.clientX, y: e.clientY };
    });

    els.phoneMirrorCanvas.addEventListener("mouseup", function (e) {
      if (!downPos || !downPx) return;
      var upPos = normCanvasPos(e.clientX, e.clientY);
      if (!upPos) return;
      var dist = Math.hypot(e.clientX - downPx.x, e.clientY - downPx.y);
      showDeskRipple(e.clientX, e.clientY);
      if (dist > 14) {
        sendAdbInput({ kind: "swipe", x1: downPos.x, y1: downPos.y, x2: upPos.x, y2: upPos.y, durationMs: 260 });
      } else {
        sendAdbInput({ kind: "tap", x: upPos.x, y: upPos.y });
      }
      downPos = null;
      downPx = null;
    });
  })();

  document.querySelectorAll("[data-adb-key]").forEach(function (btn) {
    btn.onclick = function () {
      sendAdbInput({ kind: "key", keyCode: Number(btn.getAttribute("data-adb-key")) });
    };
  });
  els.btnAdbSwipeUp.onclick = function () {
    sendAdbInput({ kind: "swipe", x1: 0.5, y1: 0.78, x2: 0.5, y2: 0.25, durationMs: 260 });
  };
  els.btnAdbSwipeDown.onclick = function () {
    sendAdbInput({ kind: "swipe", x1: 0.5, y1: 0.25, x2: 0.5, y2: 0.78, durationMs: 260 });
  };
  els.btnAdbSendText.onclick = function () {
    if (!els.adbTextInput.value) return;
    sendAdbInput({ kind: "text", text: els.adbTextInput.value });
    els.adbTextInput.value = "";
  };
  els.btnAdbOpenUrl.onclick = function () {
    if (!els.adbTextInput.value) return;
    sendAdbInput({ kind: "url", url: els.adbTextInput.value });
    toast("Đã gửi lệnh mở link trên Điện thoại!");
  };

  function updateActiveWindow(w) {
    if (!w) return;
    els.activeWindowBadge.textContent = "App đang mở: " + (w.ProcessName || "Desktop") + " → Profile tự động: " + (w.Profile || "Default");
  }

  function renderDeckStudio() {
    var list = deckButtons.filter(function (b) { return (b.Profile || "Default") === selectedDeckProfile; });
    if (!list.length) {
      els.deckPreviewGrid.innerHTML = '<div class="empty-hint">Chưa có nút nào trong profile ' + escapeHtml(selectedDeckProfile) + '. Hãy thêm ở dưới!</div>';
      return;
    }
    els.deckPreviewGrid.innerHTML = "";
    list.forEach(function (b) {
      var tile = document.createElement("div");
      tile.className = "deck-tile " + (b.Accent || "");
      tile.innerHTML =
        "<button class='d-del' title='Xóa nút'>✕</button>" +
        "<div class='d-ico'>" + escapeHtml(b.Icon) + "</div>" +
        "<div class='d-lbl'>" + escapeHtml(b.Label) + "</div>" +
        "<div class='d-val'>" + escapeHtml(b.ActionType + ": " + b.ActionValue) + "</div>";
      tile.onclick = function (e) {
        if (e.target && e.target.classList.contains("d-del")) return;
        if (ws && ws.readyState === 1) ws.send(JSON.stringify({ type: "deck_exec", id: b.Id }));
        toast("Đã chạy nút: " + b.Label);
      };
      tile.querySelector(".d-del").onclick = function (e) {
        e.stopPropagation();
        fetch("/api/deck?id=" + encodeURIComponent(b.Id), { method: "DELETE" })
          .then(function (r) { return r.json(); })
          .then(function (res) { if (res.buttons) { deckButtons = res.buttons; renderDeckStudio(); } });
      };
      els.deckPreviewGrid.appendChild(tile);
    });
  }

  function renderAndroidSync(bat, notifs, fresh) {
    if (bat && bat.Level >= 0) {
      els.batteryMetricPill.style.display = "flex";
      els.metricBattery.textContent = bat.Level + "%" + (bat.Charging ? " ⚡" : "");
      els.notifBatteryBadge.textContent = "Pin: " + bat.Level + "%" + (bat.Charging ? " (Đang sạc)" : "") + (bat.TemperatureC ? (" • " + bat.TemperatureC + "°C") : "");
    }
    var items = notifs || [];
    if (!items.length) {
      els.notifsList.innerHTML = '<div class="empty-hint">Chưa có thông báo mới từ điện thoại (hoặc chưa kết nối ADB).</div>';
    } else {
      els.notifsList.innerHTML = "";
      items.forEach(function (n) {
        var card = document.createElement("div");
        card.className = "notif-card";
        card.innerHTML =
          "<div class='notif-top'><span>" + escapeHtml(n.AppLabel || n.PackageName) + "</span>" +
          "<div class='row-gap'><span>" + escapeHtml(n.SeenAt || "") + "</span>" +
          (n.PackageName ? "<button class='btn btn-sm btn-ghost' style='padding:2px 7px; font-size:11px;' data-openpkg>📲 Mở ĐT</button>" : "") +
          "</div></div>" +
          "<div class='notif-title'>" + escapeHtml(n.Title || "(Không tiêu đề)") + "</div>" +
          "<div class='notif-body'>" + escapeHtml(n.Text || "") + "</div>";
        var openBtn = card.querySelector("[data-openpkg]");
        if (openBtn) {
          openBtn.onclick = function () {
            fetch("/api/adb/notif/open", {
              method: "POST",
              headers: { "Content-Type": "application/json" },
              body: JSON.stringify({ package: n.PackageName, serial: els.stageAdbDeviceSelect.value || "" })
            });
            toast("Đang mở " + (n.AppLabel || n.PackageName) + " trên Điện thoại!");
          };
        }
        els.notifsList.appendChild(card);
      });
    }
    if (fresh && fresh.length) {
      var latest = fresh[0];
      toast("🔔 [" + (latest.AppLabel || "ĐT") + "] " + (latest.Title || "") + ": " + (latest.Text || ""));
    }
  }

  document.querySelectorAll("[data-dprof]").forEach(function (btn) {
    btn.onclick = function () {
      document.querySelectorAll("[data-dprof]").forEach(function (b) { b.classList.remove("active"); });
      btn.classList.add("active");
      selectedDeckProfile = btn.getAttribute("data-dprof");
      renderDeckStudio();
    };
  });

  els.btnDeckAdd.onclick = function () {
    var payload = {
      Profile: selectedDeckProfile,
      Icon: els.deckNewIcon.value || "⚡",
      Label: els.deckNewLabel.value || "Nút mới",
      ActionType: els.deckNewType.value || "combo",
      ActionValue: els.deckNewValue.value || "",
      Accent: els.deckNewAccent.value || ""
    };
    fetch("/api/deck/save", {
      method: "POST",
      headers: { "Content-Type": "application/json" },
      body: JSON.stringify(payload)
    }).then(function (r) { return r.json(); }).then(function (res) {
      if (res.buttons) { deckButtons = res.buttons; renderDeckStudio(); }
      els.deckNewLabel.value = "";
      els.deckNewValue.value = "";
      toast("Đã thêm nút vào " + selectedDeckProfile + "!");
    });
  };

  els.btnDeckReset.onclick = function () {
    fetch("/api/deck/reset", { method: "POST" }).then(function (r) { return r.json(); }).then(function (res) {
      if (res.buttons) { deckButtons = res.buttons; renderDeckStudio(); }
      toast("Đã khôi phục Stream Deck mặc định!");
    });
  };

  els.btnNotifOpenPhone.onclick = function () {
    var serial = els.stageAdbDeviceSelect.value || "";
    fetch("/api/adb/launch", {
      method: "POST",
      headers: { "Content-Type": "application/json" },
      body: JSON.stringify({ serial: serial, maxSize: 1280, maxFps: 60, turnScreenOff: els.chkScrcpyOff.checked })
    }).then(function (r) { return r.json(); }).then(function (res) {
      toast(res.ok ? "Đang mở cửa sổ điều khiển ĐT!" : "Chưa có thiết bị Android ADB sẵn sàng.");
    });
  };

  function renderEdgeState(st) {
    if (!st) return;
    els.btnEdgeSwitch.textContent = st.enabled ? "🖱️ Xuyên mép: BẬT" : "🖱️ Xuyên mép: Tắt";
    els.btnEdgeSwitch.classList.toggle("btn-accent", !!st.enabled);
    if (st.inPhone) {
      var rect = els.phoneMirrorCanvas.getBoundingClientRect();
      var vRect = els.mirrorViewport.getBoundingClientRect();
      if (rect.width > 10 && rect.height > 10) {
        els.edgeVirtualCursor.style.display = "block";
        els.edgeVirtualCursor.style.left = (rect.left - vRect.left + (st.vx || 0.5) * rect.width) + "px";
        els.edgeVirtualCursor.style.top = (rect.top - vRect.top + (st.vy || 0.5) * rect.height) + "px";
      }
    } else {
      els.edgeVirtualCursor.style.display = "none";
    }
  }

  function updateEdgeConfig(enabled) {
    fetch("/api/edge/config", {
      method: "POST",
      headers: { "Content-Type": "application/json" },
      body: JSON.stringify({
        enabled: enabled,
        edge: els.edgeSideSelect.value || "right",
        serial: els.stageAdbDeviceSelect.value || ""
      })
    }).then(function (r) { return r.json(); }).then(function (res) {
      toast(res.enabled ? ("Đã bật Kéo chuột xuyên mép (" + res.edge + "). Di chuột chạm mép để sang ĐT, bấm ESC để về!") : "Đã tắt Kéo chuột xuyên mép.");
    });
  }

  els.btnEdgeSwitch.onclick = function () {
    var next = !(statusData && statusData.edgeSwitch && statusData.edgeSwitch.enabled);
    updateEdgeConfig(next);
  };
  els.edgeSideSelect.onchange = function () {
    if (statusData && statusData.edgeSwitch && statusData.edgeSwitch.enabled) {
      updateEdgeConfig(true);
    }
  };

  els.chkKeepAwake.onchange = function () {
    fetch("/api/power/config", {
      method: "POST",
      headers: { "Content-Type": "application/json" },
      body: JSON.stringify({ keepAwake: els.chkKeepAwake.checked })
    }).then(function () { toast(els.chkKeepAwake.checked ? "Đã bật giữ màn hình PC luôn sáng!" : "Đã tắt Keep-Awake."); });
  };
  els.chkProximityLock.onchange = function () {
    fetch("/api/power/config", {
      method: "POST",
      headers: { "Content-Type": "application/json" },
      body: JSON.stringify({ proximityLock: els.chkProximityLock.checked, delaySec: 15 })
    }).then(function () { toast(els.chkProximityLock.checked ? "Đã bật Tự khóa PC sau 15s khi ĐT mất kết nối!" : "Đã tắt Proximity Auto-Lock."); });
  };

  function runOcr(target) {
    toast("Đang quét chữ (" + target + ")...");
    fetch("/api/ocr/scan", {
      method: "POST",
      headers: { "Content-Type": "application/json" },
      body: JSON.stringify({ target: target, copyToClipboard: true })
    }).then(function (r) { return r.json(); }).then(function (res) {
      if (res.text) {
        els.ocrResultText.value = res.text;
        toast("Đã tách chữ & đẩy vào Clipboard 2 chiều!");
      } else {
        toast(res.error || "Không tìm thấy chữ nào trong khung hình.");
      }
    });
  }

  function refreshAiModels() {
    fetch("/api/ai/status").then(function (r) { return r.json(); }).then(function (st) {
      els.aiModelSelect.innerHTML = "";
      var models = st.models || [];
      if (!st.online || !models.length) {
        var opt = document.createElement("option");
        opt.value = "";
        opt.textContent = st.online ? "Chưa có model Ollama" : "Ollama chưa chạy (11434)";
        els.aiModelSelect.appendChild(opt);
        return;
      }
      models.forEach(function (m) {
        var opt = document.createElement("option");
        opt.value = m;
        opt.textContent = m;
        els.aiModelSelect.appendChild(opt);
      });
    });
  }

  function askAi(promptText) {
    var model = els.aiModelSelect.value;
    if (!model) { toast("Hãy bật ứng dụng Ollama trên máy để dùng AI nội bộ!"); return; }
    els.aiAnswerText.value = "Đang suy nghĩ với " + model + "...";
    fetch("/api/ai/ask", {
      method: "POST",
      headers: { "Content-Type": "application/json" },
      body: JSON.stringify({ model: model, prompt: promptText, context: els.ocrResultText.value })
    }).then(function (r) { return r.json(); }).then(function (res) {
      els.aiAnswerText.value = res.ok ? (res.answer || "") : (res.error || "Lỗi gọi Ollama");
    });
  }

  els.btnOcrLaptop.onclick = function () { runOcr("laptop"); };
  els.btnOcrPhone.onclick = function () { runOcr("phone"); };
  els.btnOcrCopy.onclick = function () {
    if (navigator.clipboard) navigator.clipboard.writeText(els.ocrResultText.value);
    toast("Đã copy!");
  };
  els.btnAiRefresh.onclick = refreshAiModels;
  els.btnAiAsk.onclick = function () {
    if (!els.aiPromptInput.value.trim()) return;
    askAi(els.aiPromptInput.value.trim());
  };
  document.querySelectorAll("[data-aiprompt]").forEach(function (btn) {
    btn.onclick = function () { askAi(btn.getAttribute("data-aiprompt")); };
  });

  function renderTunnelStatus(t) {
    if (!t) return;
    if (t.installing) {
      els.tunnelStatusLabel.style.color = "";
      els.tunnelStatusLabel.textContent = "⏳ Đang tải cloudflared.exe...";
      els.btnTunnelToggle.disabled = true;
    } else if (t.running) {
      els.tunnelStatusLabel.style.color = t.publicUrl ? "#6ee7b7" : "#fcd34d";
      els.tunnelStatusLabel.textContent = t.publicUrl ? ("🟢 Online: " + t.publicUrl) : "🟡 Đang mở đường hầm...";
      els.btnTunnelToggle.disabled = false;
      els.btnTunnelToggle.textContent = "⏹ Tắt Tunnel";
    } else if (!t.available) {
      els.tunnelStatusLabel.style.color = "";
      els.tunnelStatusLabel.textContent = "🌐 Chưa có cloudflared.exe";
      els.btnTunnelToggle.disabled = false;
      els.btnTunnelToggle.textContent = "⬇ Tải & Bật 4G";
    } else if (t.error) {
      els.tunnelStatusLabel.style.color = "#fda4af";
      els.tunnelStatusLabel.textContent = "⚠️ " + (t.message || "Lỗi mở Tunnel 4G");
      els.btnTunnelToggle.disabled = false;
      els.btnTunnelToggle.textContent = "🌐 Thử bật lại";
    } else {
      els.tunnelStatusLabel.style.color = "";
      els.tunnelStatusLabel.textContent = "🌐 Tunnel 4G: Đang tắt";
      els.btnTunnelToggle.disabled = false;
      els.btnTunnelToggle.textContent = "🌐 Bật Tunnel 4G";
    }
  }

  function renderPowerTimer(pt) {
    if (!pt || !pt.remainingSeconds || pt.remainingSeconds <= 0) {
      els.powerTimerPill.style.display = "none";
      els.btnCancelPowerTimer.style.display = "none";
      return;
    }
    var m = Math.floor(pt.remainingSeconds / 60);
    var s = pt.remainingSeconds % 60;
    els.powerTimerPill.style.display = "flex";
    els.btnCancelPowerTimer.style.display = "inline-block";
    els.metricPowerTimer.textContent = (pt.action || "sleep").toUpperCase() + " " + m + ":" + (s < 10 ? "0" + s : s);
  }

  function renderAuditLog(entries) {
    if (!entries || !entries.length) {
      els.auditLogList.innerHTML = '<div class="empty-hint">Chưa có sự kiện nào.</div>';
      return;
    }
    els.auditLogList.innerHTML = "";
    entries.forEach(function (e) {
      var card = document.createElement("div");
      card.className = "notif-card";
      card.innerHTML =
        "<div class='notif-top'><span>" + escapeHtml(e.Event) + "</span><span>" + escapeHtml(e.Time) + "</span></div>" +
        "<div class='notif-body'>" + escapeHtml(e.Detail) + "</div>";
      els.auditLogList.appendChild(card);
    });
  }

  document.querySelectorAll("[data-qrmode]").forEach(function (b) {
    b.onclick = function () {
      document.querySelectorAll("[data-qrmode]").forEach(function (x) { x.classList.remove("active"); });
      b.classList.add("active");
      qrMode = b.getAttribute("data-qrmode");
      updateQrAndUrl();
    };
  });

  els.btnTunnelToggle.onclick = function () {
    var t = statusData && statusData.tunnel;
    if (t && t.running) {
      fetch("/api/tunnel/stop", { method: "POST" }).then(function (r) { return r.json(); }).then(function (res) {
        if (statusData) statusData.tunnel = res.tunnel;
        renderTunnelStatus(res.tunnel);
        updateQrAndUrl();
        toast("Đã tắt Cloudflare Tunnel.");
      });
    } else if (!t || !t.available) {
      toast("Đang tải cloudflared.exe (~30MB)...");
      fetch("/api/tunnel/install", { method: "POST" }).then(function (r) { return r.json(); }).then(function (res) {
        if (res.tunnel) renderTunnelStatus(res.tunnel);
      });
    } else {
      toast("Đang mở Tunnel Từ Xa (tự bật bảo mật PIN)...");
      fetch("/api/tunnel/start", { method: "POST" }).then(function (r) { return r.json(); }).then(function (res) {
        if (statusData) statusData.tunnel = res.tunnel;
        renderTunnelStatus(res.tunnel);
        qrMode = "tunnel";
        document.querySelectorAll("[data-qrmode]").forEach(function (x) { x.classList.toggle("active", x.getAttribute("data-qrmode") === "tunnel"); });
        updateQrAndUrl();
      });
    }
  };

  els.btnPanicReset.onclick = function () {
    fetch("/api/security/panic", { method: "POST" }).then(function (r) { return r.json(); }).then(function (res) {
      toast("🚨 Đã ngắt " + (res.kicked || 0) + " thiết bị & đổi sang PIN mới: " + (res.pin || ""));
    });
  };

  document.querySelectorAll("[data-pwr]").forEach(function (b) {
    b.onclick = function () {
      var act = b.getAttribute("data-pwr");
      var mins = Number(b.getAttribute("data-mins") || 0);
      fetch("/api/power/timer", {
        method: "POST",
        headers: { "Content-Type": "application/json" },
        body: JSON.stringify({ action: act, minutes: mins })
      }).then(function () {
        toast(mins > 0 ? ("⏰ Đã hẹn giờ " + act + " sau " + mins + " phút") : ("Đã thực thi: " + act));
      });
    };
  });

  function cancelPowerTimer() {
    fetch("/api/power/timer", {
      method: "POST",
      headers: { "Content-Type": "application/json" },
      body: JSON.stringify({ cancel: true })
    }).then(function () { toast("Đã hủy hẹn giờ nguồn!"); });
  }
  els.btnCancelPowerTimer.onclick = cancelPowerTimer;
  els.powerTimerPill.onclick = cancelPowerTimer;

  setInterval(refreshAdb, 5000);

  function applyExtendedStatus(ext) {
    if (!ext) return;
    var isExtend = ext.mode === "extend";
    if (els.btnModeMirror) els.btnModeMirror.classList.toggle("active", !isExtend);
    if (els.btnModeExtend) els.btnModeExtend.classList.toggle("active", isExtend);
    if (els.btnStopExtend) els.btnStopExtend.style.display = isExtend ? "inline-block" : "none";
    if (els.extendStateBadge) {
      if (!isExtend) {
        els.extendStateBadge.textContent = "🪞 Bản sao";
        els.extendStateBadge.style.color = "#cbd5e1";
      } else if (ext.state === "transient_disconnect") {
        els.extendStateBadge.textContent = "📡 Mất Wi-Fi tạm — đang giữ chỗ";
        els.extendStateBadge.style.color = "#fcd34d";
      } else if (ext.pinWindowActive && ext.pinnedTitle) {
        els.extendStateBadge.textContent = "📌 Ghim: " + ext.pinnedTitle.slice(0, 22);
        els.extendStateBadge.style.color = "#34d399";
      } else {
        els.extendStateBadge.textContent = ext.hasSecondaryMonitor ? "🖥️+ Màn #2 mở rộng" : "🖥️+ Mở rộng";
        els.extendStateBadge.style.color = "#38bdf8";
      }
    }
    if (els.pinWindowSelect && ext.pinnedHwnd) {
      els.pinWindowSelect.value = String(ext.pinnedHwnd);
    }
  }

  function refreshOpenWindows() {
    if (!els.pinWindowSelect) return;
    fetch("/api/display/windows")
      .then(function (r) { return r.json(); })
      .then(function (data) {
        var wins = data.windows || [];
        var prev = els.pinWindowSelect.value;
        els.pinWindowSelect.innerHTML = "";
        if (!wins.length) {
          var emp = document.createElement("option");
          emp.value = "";
          emp.textContent = "-- Chưa có cửa sổ mở --";
          els.pinWindowSelect.appendChild(emp);
        } else {
          wins.forEach(function (w) {
            var o = document.createElement("option");
            o.value = String(w.Hwnd);
            o.textContent = "[" + (w.ProcessName || "App") + "] " + w.Title;
            els.pinWindowSelect.appendChild(o);
          });
          if (prev) els.pinWindowSelect.value = prev;
        }
        if (data.extended) applyExtendedStatus(data.extended);
      });
  }

  if (els.btnModeMirror) {
    els.btnModeMirror.onclick = function () {
      fetch("/api/display/mode", {
        method: "POST",
        headers: { "Content-Type": "application/json" },
        body: JSON.stringify({ mode: "mirror", action: "stop_extend" })
      }).then(function (r) { return r.json(); }).then(function (res) {
        if (res.summary) toast(res.summary);
        if (res.extended) applyExtendedStatus(res.extended);
      });
    };
  }
  if (els.btnModeExtend) {
    els.btnModeExtend.onclick = function () {
      fetch("/api/display/mode", {
        method: "POST",
        headers: { "Content-Type": "application/json" },
        body: JSON.stringify({ mode: "extend" })
      }).then(function (r) { return r.json(); }).then(function (res) {
        if (res.summary) toast(res.summary);
        if (res.extended) applyExtendedStatus(res.extended);
        refreshOpenWindows();
      });
    };
  }
  if (els.btnRefreshWindows) els.btnRefreshWindows.onclick = refreshOpenWindows;
  if (els.btnPinSelectedWin) {
    els.btnPinSelectedWin.onclick = function () {
      var hwnd = Number((els.pinWindowSelect && els.pinWindowSelect.value) || 0);
      fetch("/api/display/pin-window", {
        method: "POST",
        headers: { "Content-Type": "application/json" },
        body: JSON.stringify({ hwnd: hwnd })
      }).then(function (r) { return r.json(); }).then(function (res) {
        toast(res.ok ? ("📌 Đã ghim độc lập: " + res.title) : ("⚠️ " + (res.error || "Không ghim được")));
        if (res.extended) applyExtendedStatus(res.extended);
      });
    };
  }
  if (els.btnShuttleWin) {
    els.btnShuttleWin.onclick = function () {
      fetch("/api/display/shuttle", { method: "POST" }).then(function (r) { return r.json(); }).then(function (res) {
        if (res.summary) toast(res.summary);
        if (res.extended) applyExtendedStatus(res.extended);
      });
    };
  }
  if (els.btnRescueWins) {
    els.btnRescueWins.onclick = function () {
      fetch("/api/display/rescue", { method: "POST" }).then(function (r) { return r.json(); }).then(function (res) {
        if (res.summary) toast("🛟 " + res.summary);
        if (res.extended) applyExtendedStatus(res.extended);
      });
    };
  }
  if (els.btnStopExtend) {
    els.btnStopExtend.onclick = function () {
      fetch("/api/display/mode", {
        method: "POST",
        headers: { "Content-Type": "application/json" },
        body: JSON.stringify({ mode: "mirror", action: "stop_extend" })
      }).then(function (r) { return r.json(); }).then(function (res) {
        if (res.summary) toast("⏹ " + res.summary);
        if (res.extended) applyExtendedStatus(res.extended);
      });
    };
  }

  function renderAppSettings(cfg, receivedDir, sharedDir, dataDir) {
    if (!cfg) return;
    if (els.chkSetStartWithWin) els.chkSetStartWithWin.checked = !!cfg.StartWithWindows;
    if (els.chkSetSilentTray) els.chkSetSilentTray.checked = !!cfg.SilentTrayStartup;
    if (els.chkSetAutoHttps) els.chkSetAutoHttps.checked = !!cfg.AutoStartHttps;
    if (els.numSetHttpPort) els.numSetHttpPort.value = cfg.HttpPort || 9876;
    if (els.chkSetKeepFixedPin) els.chkSetKeepFixedPin.checked = !!cfg.KeepFixedPin;
    if (els.txtSetFixedPin && document.activeElement !== els.txtSetFixedPin) {
      els.txtSetFixedPin.value = cfg.FixedPin || "";
    }
    if (els.numSetProxDelay) els.numSetProxDelay.value = cfg.ProximityDelaySec || 15;
    if (els.chkSetReplayEnabled) els.chkSetReplayEnabled.checked = !!cfg.ReplayEnabled;
    if (els.selSetReplayMb) els.selSetReplayMb.value = String(cfg.ReplayMaxMb || 96);
    if (els.txtSetFilesRoot && document.activeElement !== els.txtSetFilesRoot) {
      els.txtSetFilesRoot.value = cfg.CustomFilesRoot || "";
    }
    if (els.setEffectiveDirs) {
      var parts = [];
      if (dataDir) parts.push("Config: " + dataDir + "\\AppSettings.json");
      if (receivedDir) parts.push("Nhận: " + receivedDir);
      if (sharedDir) parts.push("Chia sẻ: " + sharedDir);
      if (parts.length) els.setEffectiveDirs.textContent = parts.join("  •  ");
    }
  }

  function loadAppSettings() {
    fetch("/api/app-settings")
      .then(function (r) { return r.json(); })
      .then(function (res) {
        if (res && res.settings) renderAppSettings(res.settings, res.receivedDir, res.sharedDir, res.dataDir);
      });
  }

  if (els.btnSaveAppSettings) {
    els.btnSaveAppSettings.onclick = function () {
      var payload = {
        startWithWindows: !!(els.chkSetStartWithWin && els.chkSetStartWithWin.checked),
        silentTrayStartup: !!(els.chkSetSilentTray && els.chkSetSilentTray.checked),
        autoStartHttps: !!(els.chkSetAutoHttps && els.chkSetAutoHttps.checked),
        httpPort: Number((els.numSetHttpPort && els.numSetHttpPort.value) || 9876),
        keepFixedPin: !!(els.chkSetKeepFixedPin && els.chkSetKeepFixedPin.checked),
        fixedPin: (els.txtSetFixedPin && els.txtSetFixedPin.value.trim()) || "",
        proximityDelaySec: Number((els.numSetProxDelay && els.numSetProxDelay.value) || 15),
        replayEnabled: !!(els.chkSetReplayEnabled && els.chkSetReplayEnabled.checked),
        replayMaxMb: Number((els.selSetReplayMb && els.selSetReplayMb.value) || 96),
        customFilesRoot: (els.txtSetFilesRoot && els.txtSetFilesRoot.value.trim()) || ""
      };
      fetch("/api/app-settings", {
        method: "POST",
        headers: { "Content-Type": "application/json" },
        body: JSON.stringify(payload)
      }).then(function (r) { return r.json(); }).then(function (res) {
        if (res.ok) {
          renderAppSettings(res.settings, res.receivedDir, res.sharedDir, "");
          toast("✅ Đã lưu cài đặt vào AppSettings.json!");
          refreshFiles();
        } else {
          toast("⚠️ Không lưu được cài đặt.");
        }
      });
    };
  }

  if (els.btnResetAppSettings) {
    els.btnResetAppSettings.onclick = function () {
      fetch("/api/app-settings/reset", { method: "POST" })
        .then(function (r) { return r.json(); })
        .then(function (res) {
          if (res.ok) {
            renderAppSettings(res.settings, res.receivedDir, res.sharedDir, "");
            toast("↺ Đã khôi phục cài đặt về mặc định!");
            refreshFiles();
          }
        });
    };
  }

  connectWs();
  refreshFiles();
  refreshAdb();
  refreshAiModels();
  refreshOpenWindows();
})();
