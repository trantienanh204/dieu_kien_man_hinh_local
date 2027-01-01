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

  async function api(path, options, done, onError) {
    var data;
    try {
      var response = await fetch(path, options);
      data = await response.json();
      var success = data && data.ok;
      if (success === undefined && data) {
        // Some routes return a snapshot or a launch flag instead of an ok field.
        if (path === "/api/pin/rotate") success = !!data.pin;
        else if (path === "/api/settings" || path === "/api/power/config") success = !!data.stream;
        else if (path.endsWith("/install")) success = data.started;
        else success = !options && !data.error;
      }
      if (!response.ok || success !== true) {
        throw new Error(data && (data.error || data.message || data.summary || data.status?.LastMessage || data.tunnel?.message) ||
          (response.ok ? "Máy chủ chưa xác nhận thao tác" : "HTTP " + response.status));
      }
    } catch (err) {
      toast("⚠️ " + err.message);
      if (onError) onError(err);
      return;
    }
    if (done) done(data);
  }

  function post(path, body, done, onError) {
    return api(path, {
      method: "POST",
      headers: { "Content-Type": "application/json" },
      body: JSON.stringify(body)
    }, done, onError);
  }

  async function copyText(value, message) {
    if (!value || !navigator.clipboard?.writeText) return toast("Không thể sao chép. Hãy chọn và sao chép thủ công.");
    try {
      await navigator.clipboard.writeText(value);
      toast(message);
    } catch (err) {
      toast("Không thể sao chép. Hãy kiểm tra quyền clipboard.");
    }
  }

  function sendCommand(payload) {
    if (ws && ws.readyState === 1) {
      try { ws.send(JSON.stringify(payload)); return true; } catch (err) {}
    }
    toast("Mất kết nối, chưa gửi lệnh.");
    return false;
  }

  var formatBytes = window.TransferQueue.formatBytes;

  function connectWs() {
    if (stopped) return;
    var proto = location.protocol === "https:" ? "wss://" : "ws://";
    ws = new WebSocket(proto + location.host + "/ws?role=desktop&device=LaptopStudio");
    ws.binaryType = "arraybuffer";

    ws.onopen = function () {
      els.wsStatusDot.classList.remove("off");
      els.wsStatusText.textContent = "Đã kết nối";
    };

    ws.onclose = function () {
      if (stopped) return;
      exitDialog.close();
      exitButton.disabled = true;
      clearPhoneMirrorCanvas("Mất kết nối máy chủ");
      els.wsStatusDot.classList.add("off");
      els.wsStatusText.textContent = "Đang kết nối lại...";
      unavailableQr("Mất kết nối với NexLink. Kiểm tra biểu tượng ở khay hệ thống hoặc mở lại ứng dụng.");
      networkSamples.clear();
      renderNetwork();
      document.getElementById("adaptiveHint").hidden = true;
      setTimeout(connectWs, 1500);
    };

    ws.onmessage = function (ev) {
      if (typeof ev.data === "string") {
        var msg = JSON.parse(ev.data);
        if (msg.type === "app_exiting") return finishExit();
        if (msg.type === "welcome") {
          document.getElementById("exitSection").hidden = !msg.canExitApp;
          exitButton.disabled = !msg.canExitApp;
          applyStatus(msg.status);
          if (typeof msg.clipboard === "string") updateClipboardView(msg.clipboard, false);
          if (msg.deckButtons) { deckButtons = msg.deckButtons; renderDeckStudio(); }
          if (msg.activeWindow) updateActiveWindow(msg.activeWindow);
          if (msg.androidBattery || msg.androidNotifications) renderAndroidSync(msg.androidBattery, msg.androidNotifications, []);
          if (msg.audit) renderAuditLog(msg.audit);
        } else if (msg.type === "command_result") {
          if (msg.command === "app_exit") resetExit();
          if (msg.ok !== true) toast(msg.error || "Không thực hiện được lệnh.");
          else if (msg.command === "clipboard_push") toast("Đã cập nhật bộ nhớ tạm.");
        } else if (msg.type === "status") {
          applyStatus(msg.status);
        } else if (msg.type === "replay_status") {
          renderReplay(msg);
        } else if (msg.type === "network") {
          networkSamples.set(msg.id, { rtt: msg.rttMs, fps: msg.displayFps, at: Date.now() });
          renderNetwork();
        } else if (msg.type === "telemetry") {
          document.getElementById("adaptiveHint").hidden = !msg.adjusting;
          els.metricFps.textContent = msg.fps || 0;
          els.metricBw.textContent = Math.round((msg.bytesPerSec || 0) / 1024) + " KB/s";
        } else if (msg.type === "studio_mode") {
          if (els.studioModeSelect && msg.mode) els.studioModeSelect.value = msg.mode;
        } else if (msg.type === "replay_saved") {
          toast(msg.ok ? ("🎬 Đã lưu Replay: " + msg.name + " (" + msg.frames + " frames)") : ("⚠️ Lỗi lưu Replay: " + (msg.error || "Rỗng")));
        } else if (msg.type === "extended_notice") {
          if (msg.message) toast(msg.message);
        } else if (msg.type === "clipboard_update") {
          updateClipboardView(msg.text || "", true);
        } else if (msg.type === "files_updated") {
          refreshFiles();
          if (msg.saved) toast("Đã nhận tệp: " + msg.saved);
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
            clearPhoneMirrorCanvas("Đang chờ hình từ " + (msg.source || "điện thoại"));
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
    els.mirrorViewport.classList.remove("live");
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
      els.mirrorViewport.classList.add("live");
      els.mirrorEmptyOverlay.style.display = "none";
      els.phoneMirrorDot.classList.remove("off");
      els.phoneMirrorLabel.textContent = "Live " + img.width + "×" + img.height;
    };
    img.src = url;
  }

  function renderReplay(r) {
    var disabled = r.enabled === false && !r.privacyPaused;
    var ready = !disabled && !r.privacyPaused && r.bufferedFrames > 0;
    var seconds = r.bufferedSeconds > 0 ? r.bufferedSeconds + "s" : "<1s";
    els.chkReplayPrivacy.checked = !!r.privacyPaused;
    els.chkReplayPrivacy.disabled = disabled;
    els.btnSaveReplay30s.disabled = !ready;
    els.btnSaveReplay30s.textContent = ready ? "⏪ Lưu " + seconds : "⏪ Lưu Replay";
    var label = r.privacyPaused ? "Riêng tư · đã xóa đệm" : disabled ? "Replay đã tắt" :
      (ready ? "Đang đệm " + seconds : "Đang chờ hình") + " · " + (r.bufferedMB || 0).toFixed(1) + " MB";
    els.btnSaveReplay30s.title = ready ? "Lưu đoạn đang có trong bộ đệm" : label;
    els.replayTelemetryPill.textContent = label;
  }

  window.savePrivacy = function (replay, photo, done) {
    post("/api/app-settings", {
      replayEnabled: replay, autoPhotoClip: photo, privacyConfigured: true, applyStartup: false
    }, function (result) {
      renderAppSettings(result.settings, result.receivedDir, result.sharedDir, "");
      done(true);
    }, function () { done(false); });
  };

  var networkSamples = new Map();
  function renderNetwork() {
    networkSamples.forEach(function (sample, id) {
      if (Date.now() - sample.at > 6500) networkSamples.delete(id);
    });
    els.clientsList.querySelectorAll(".client-item").forEach(function (row) {
      var sample = networkSamples.get(row.querySelector("[data-kick]").dataset.kick);
      var label = row.querySelector(".client-network");
      if (!sample) {
        label.textContent = "Chưa có số đo";
        return;
      }
      var quality = sample.rtt < 80 ? "Tốt" : sample.rtt < 180 ? "Khá" : "Chậm";
      label.textContent = quality + " · " + sample.rtt + " ms · " + sample.fps + " FPS";
      if (sample.rtt >= 180) label.textContent += " · Thử giảm độ phân giải";
    });
  }
  setInterval(renderNetwork, 2500);

  function applyStatus(s) {
    if (!s) return;
    statusData = s;
    window.NexLayout.sync(s);
    document.getElementById("appVersion").textContent = s.version ? "v" + s.version : "";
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
    if (s.replay) renderReplay(s.replay);
    if (s.httpsRunning) {
      els.btnToggleHttps.textContent = "Tắt HTTPS (:" + s.httpsPort + ")";
      els.btnToggleHttps.classList.add("btn-accent");
      if (els.httpsHintText) {
        els.httpsHintText.textContent = s.httpsCertFingerprint
          ? ("🔒 HTTPS đang bật — SHA-256: " + s.httpsCertFingerprint.slice(0, 29) + "…")
          : "🔒 HTTPS LAN đang bật.";
        els.httpsHintText.title = s.httpsCertFingerprint || "";
      }
    } else {
      els.btnToggleHttps.textContent = "Bật HTTPS LAN";
      els.btnToggleHttps.classList.remove("btn-accent");
      if (els.httpsHintText) {
        els.httpsHintText.textContent = "⚠️ Đang chạy HTTP chưa mã hóa. Nên bật HTTPS LAN khi dùng Wi-Fi công cộng / để mở camera.";
        els.httpsHintText.title = "";
      }
    }

    var stream = s.stream || {};
    if (els.chkFocusWindow) els.chkFocusWindow.checked = !!stream.focusWindow;
    els.qualityRange.value = stream.quality || 62;
    els.qualityVal.textContent = (stream.quality || 62) + "%";
    els.maxWidthSelect.value = String(stream.maxWidth || 1280);
    els.fpsSelect.value = String(stream.targetFps || 24);
    els.btnPauseStream.textContent = stream.paused ? "Tiếp tục chiếu" : "Tạm dừng chiếu";
    els.metricFps.textContent = stream.actualFps || 0;
    els.metricBw.textContent = Math.round((stream.bytesPerSec || 0) / 1024) + " KB/s";

    var addrs = s.addresses || [];
    if (els.ipSelect.options.length !== addrs.length || addrs.some(function (a, i) {
      return els.ipSelect.options[i].value !== a.Ip;
    })) {
      els.ipSelect.innerHTML = "";
      addrs.forEach(function (a) {
        var opt = document.createElement("option");
        opt.value = a.Ip;
        opt.textContent = "[" + a.Kind + "] " + a.Ip + " (" + a.Name + ")";
        els.ipSelect.appendChild(opt);
      });
    }
    if (!addrs.some(function (a) { return a.Ip === selectedIp; })) selectedIp = addrs.length ? addrs[0].Ip : "";
    if (selectedIp) els.ipSelect.value = selectedIp;
    updateQrAndUrl();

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

    var mobiles = (s.clients || []).filter(function (c) { return c.role === "mobile"; });
    els.metricClients.textContent = String(mobiles.length);
    if (mobiles.length > 0 && mobiles[0].remoteIp) {
      var cleanPhoneIp = mobiles[0].remoteIp.replace("::ffff:", "");
      if (!els.stagePairHost.value) els.stagePairHost.placeholder = cleanPhoneIp + ":Cổng_ghép_đôi";
      if (!els.stageConnectHost.value) els.stageConnectHost.placeholder = cleanPhoneIp + ":Cổng_kết_nối";
    }
    if (mobiles.length === 0) {
      els.clientsList.innerHTML = '<div class="empty-hint">Chưa có thiết bị kết nối.</div>';
    } else {
      els.clientsList.innerHTML = "";
      mobiles.forEach(function (c) {
        var row = document.createElement("div");
        row.className = "client-item";
        var code = c.sessionCode ? " · #" + c.sessionCode : "";
        var access = c.readOnly ? "Chỉ xem" : "Điều khiển";
        row.innerHTML = "<div><strong>" + escapeHtml(c.deviceName + code) + "</strong><div class='file-sub'>" +
          access + " · " + escapeHtml(c.remoteIp || "") + "</div><div class='client-network'></div></div>" +
          "<div class='row-gap'>" +
          "<button class='btn btn-sm btn-ghost' data-kick='" + escapeHtml(c.id) + "' title='Ngắt kết nối thiết bị này'>✕</button></div>";
        var kick = row.querySelector("[data-kick]");
        kick.title = "Ngắt phiên " + c.deviceName + code + " (" + access + ")";
        kick.setAttribute("aria-label", kick.title);
        kick.onclick = function () {
          if (!confirm(kick.title + "?")) return;
          post("/api/clients/disconnect", { id: c.id }, function () { toast("Đã ngắt kết nối " + c.deviceName); });
        };
        els.clientsList.appendChild(row);
      });
    }
    renderNetwork();
  }

  var networkAdvice = document.getElementById("networkAdvice");
  document.getElementById("refreshNetwork").onclick = async function () {
    this.disabled = true;
    networkAdvice.textContent = "Đang kiểm tra…";
    try {
      await api("/api/info", null, applyStatus, function () {
        unavailableQr("Không liên lạc được với NexLink. Mở lại ứng dụng trên máy tính.");
      });
    } finally { this.disabled = false; }
  };

  function unavailableQr(message) {
    networkAdvice.textContent = message;
    els.mobileUrlInput.value = "";
    els.btnCopyUrl.disabled = true;
    els.pinBadge.textContent = "Chưa sẵn sàng";
    els.qrContainer.replaceChildren();
    els.qrContainer.hidden = true;
    document.getElementById("qrHint").textContent = message;
    if (qrModalEl.open) qrModalEl.close();
  }

  function updateQrAndUrl() {
    if (!statusData) return;
    if (!ws || ws.readyState !== 1) return unavailableQr("Đang chờ kết nối lại với NexLink.");
    var lan = els.ipSelect.value;
    if ((qrMode === "control" || qrMode === "view") && (!lan || lan.startsWith("127.") || lan === "::1"))
      return unavailableQr("Chưa có địa chỉ mạng nội bộ. Kết nối laptop với Wi-Fi hoặc cắm cáp mạng rồi kiểm tra lại.");
    var url = "";
    if (qrMode === "tunnel") {
      var pub = statusData.tunnel && statusData.tunnel.running && statusData.tunnel.publicUrl;
      if (pub) {
        url = pub + "/mobile" + (statusData.pin ? ("?pin=" + encodeURIComponent(statusData.pin)) : "");
        els.pinBadge.textContent = "PIN Từ xa: " + (statusData.pin || "----");
      } else {
        var tunnel = statusData.tunnel;
        return unavailableQr(tunnel?.running || tunnel?.error
          ? tunnel.message || "Đang chờ liên kết từ xa…" : "Bật kết nối từ xa bên dưới để tạo mã QR.");
      }
    } else if (qrMode === "usb") {
      var device = adbStatusCache?.Devices?.find(d => d.Serial === els.stageAdbDeviceSelect.value);
      if (!device || device.Transport !== "USB")
        return unavailableQr("Cắm cáp dữ liệu, bật gỡ lỗi USB và chọn thiết bị USB. Bạn cũng có thể kết nối qua Wi-Fi.");
      if (device.State !== "device")
        return unavailableQr("Mở khóa điện thoại và cho phép gỡ lỗi USB trên thiết bị này.");
      if (!device.UsbReverseActive || adbStatusCache.ReverseHttpPort !== statusData.httpPort ||
          (statusData.httpsRunning && adbStatusCache.ReverseHttpsPort !== statusData.httpsPort))
        return unavailableQr("Đang chờ chuyển tiếp cổng. Bấm nút USB trên bảng Android để thử lại.");
      var schemeU = statusData.httpsRunning ? "https" : "http";
      var portU = statusData.httpsRunning ? statusData.httpsPort : statusData.httpPort;
      var pinU = statusData.pinRequired && statusData.pin ? ("?pin=" + encodeURIComponent(statusData.pin)) : "";
      url = schemeU + "://127.0.0.1:" + portU + "/mobile" + pinU;
      els.pinBadge.textContent = "USB • PIN: " + (statusData.pin || "----");
    } else if (qrMode === "view") {
      var ipV = lan;
      var schemeV = statusData.httpsRunning ? "https" : "http";
      var portV = statusData.httpsRunning ? statusData.httpsPort : statusData.httpPort;
      url = schemeV + "://" + ipV + ":" + portV + "/mobile?mode=view&pin=" + encodeURIComponent(statusData.viewerPin || "");
      els.pinBadge.textContent = "PIN Xem: " + (statusData.viewerPin || "----");
    } else {
      var ip = lan;
      var useHttps = statusData.httpsRunning;
      var scheme = useHttps ? "https" : "http";
      var port = useHttps ? statusData.httpsPort : statusData.httpPort;
      var pinPart = statusData.pinRequired && statusData.pin ? ("?pin=" + encodeURIComponent(statusData.pin)) : "";
      url = scheme + "://" + ip + ":" + port + "/mobile" + pinPart;
      els.pinBadge.textContent = statusData.pinRequired ? ("PIN: " + (statusData.pin || "----")) : "PIN: TẮT";
    }
    els.btnCopyUrl.disabled = false;
    els.qrContainer.hidden = false;
    document.getElementById("qrHint").textContent = "";
    els.mobileUrlInput.value = url;
    var connected = (statusData.clients || []).filter(c => c.role === "mobile").length;
    var help = qrMode === "usb" ? "Đã chuyển tiếp cổng USB. Giữ cáp kết nối khi quét QR." :
      qrMode === "tunnel" ? "Đã có liên kết từ xa. Kiểm tra Internet trên cả hai máy." :
      "Địa chỉ " + lan + ". Dùng cùng mạng nội bộ. Nếu quét không được, kiểm tra địa chỉ mạng trong Nâng cao và quyền tường lửa trên mạng riêng.";
    networkAdvice.textContent = (connected ? connected + " điện thoại đang kết nối. " : "") + help +
      (qrMode === "view" ? " Dùng PIN Xem để vào phiên chỉ xem." : "");
    if (window.NexQR.renderInto) {
      window.NexQR.renderInto(els.qrContainer, url, 240);
    } else {
      els.qrContainer.innerHTML = window.NexQR.renderSvg(url, 220);
    }
    var modal = document.getElementById("qrModal");
    if (modal.open) {
      var mBox = document.getElementById("qrModalBox");
      if (window.NexQR.renderInto) window.NexQR.renderInto(mBox, url, 360);
      var mUrl = document.getElementById("qrModalUrl");
      if (mUrl) mUrl.textContent = url;
    }
  }

  function postSettings(patch) {
    post("/api/settings", patch, applyStatus, function () { applyStatus(statusData); });
  }

  function refreshFiles() {
    api("/api/files", null, function (data) {
      renderFileList(els.receivedList, data.received || [], "received");
      renderFileList(els.sharedList, data.shared || [], "shared");
    });
  }

  function renderFileList(container, items, bucket) {
    if (!items.length) {
      container.innerHTML = '<div class="empty-hint">Chưa có tệp.</div>';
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
        "<a class='btn btn-sm btn-ghost'>Tải</a>" +
          (bucket === "shared" ? "<button class='btn btn-sm btn-ghost' data-unshare>Ngừng chia sẻ</button>" : "") +
          "<button class='btn btn-sm btn-ghost' data-del='" + escapeHtml(f.Name) + "'>Xóa</button>" +
        "</div>";
      row.querySelector("a").href = "/api/files/download?bucket=" + bucket + "&name=" + encodeURIComponent(f.Name);
      row.querySelectorAll("a,button").forEach(function (action) {
        action.setAttribute("aria-label", action.textContent + " " + f.Name + (bucket === "shared" ? " · Đang chia sẻ" : " · Đã nhận"));
      });
      var stop = row.querySelector("[data-unshare]");
      if (stop) stop.onclick = function () {
        if (!confirm("Ngừng chia sẻ “" + f.Name + "”? Bản lưu sẽ được chuyển vào thư mục UnsharedFiles trên máy tính.")) return;
        post("/api/files/unshare", { name: f.Name }, function (res) {
          toast("Đã giữ " + res.name + " trong thư mục Đã ngừng chia sẻ.");
          refreshFiles();
        });
      };
      row.querySelector("[data-del]").onclick = function () {
        var folder = bucket === "shared" ? "SharedFiles" : "ReceivedFiles";
        if (!confirm("Xóa vĩnh viễn “" + f.Name + "” khỏi " + folder + "? Không thể hoàn tác.")) return;
        api("/api/files?bucket=" + bucket + "&name=" + encodeURIComponent(f.Name), { method: "DELETE" }, refreshFiles);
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

  function uploadFileChunked(bucket, file, onProgress, signal) {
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
      signal: signal,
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
          signal: signal,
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
          if (signal.aborted) throw err;
          if (err && err.fatal) throw err;
          return { retryNet: true, err: err };
        }).then(function (stepRes) {
          if (stepRes.retry) return nextChunk();
          if (stepRes.retryNet) {
            if (retryCount >= MAX_RETRIES) throw (stepRes.err || new Error("Mất kết nối khi gửi tệp"));
            retryCount++;
            return fetch("/api/files/upload/status?bucket=" + encodeURIComponent(bucket) + "&id=" + encodeURIComponent(id), {
              signal: signal,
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
        if (signal.aborted) throw new DOMException("Đã hủy", "AbortError");
        return computeOptionalSha256(file);
      }).then(function (sha256) {
        var compAttempt = 0;
        function sendComplete() {
          return fetch("/api/files/upload/complete", {
            signal: signal,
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
            if (signal.aborted) throw err;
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

  var uploadSharedFiles = window.TransferQueue.create(els.sharedUploadStatus,
    uploadFileChunked.bind(null, "shared"), refreshFiles);

  var clipDirty = false;
  var clipNotice = document.getElementById("clipNotice");
  var clipPreview = document.getElementById("clipPreview");
  var btnPreviewClip = document.getElementById("btnPreviewClip");
  els.clipTextarea.oninput = function () { clipDirty = true; };
  btnPreviewClip.onclick = function () {
    clipPreview.hidden = !clipPreview.hidden;
    btnPreviewClip.textContent = clipPreview.hidden ? "Xem" : "Ẩn";
  };
  document.getElementById("btnReplaceClip").onclick = function () {
    clipDirty = false;
    updateClipboardView(clipPreview.textContent, false);
  };

  function updateClipboardView(text, recordHistory) {
    if (clipDirty && els.clipTextarea.value !== text) {
      clipNotice.hidden = false;
      clipPreview.textContent = text;
    } else {
      if (els.clipTextarea.value !== text) els.clipTextarea.value = text;
      clipDirty = false;
      clipNotice.hidden = clipPreview.hidden = true;
      clipPreview.textContent = "";
      btnPreviewClip.textContent = "Xem";
    }
    if (recordHistory && text && clipHistory[0] !== text) {
      clipHistory.unshift(text);
      if (clipHistory.length > 15) clipHistory.pop();
      els.clipHistory.innerHTML = "";
      clipHistory.forEach(function (item) {
        var div = document.createElement("button");
        div.className = "clip-item";
        div.textContent = item;
        div.onclick = function () {
          if (clipDirty && els.clipTextarea.value !== item) {
            updateClipboardView(item, false);
            return;
          }
          updateClipboardView(item, false);
          sendCommand({ type: "clipboard_push", text: item });
        };
        els.clipHistory.appendChild(div);
      });
    }
  }

  function refreshAdb() {
    api("/api/adb/status", null, renderAdbStatus, function () {
      adbStatusCache = null;
      if (qrMode === "usb") unavailableQr("Chưa kiểm tra được thiết bị USB. Hãy quét lại.");
    });
  }

  function renderAdbStatus(st) {
    if ((adbStatusCache?.WebStreamConnecting || adbStatusCache?.WebStreamRunning) &&
        !st.WebStreamConnecting && !st.WebStreamRunning) {
      clearPhoneMirrorCanvas(st.LastMessage || "Đã dừng chiếu Web ADB.");
    }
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
          post("/api/adb/open-driver-tools", {}, function () {
            toast("Đã mở Windows Optional Updates & Device Manager để cài Android ADB Driver!");
          });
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
      emptyOpt.textContent = needInstall ? "Chưa cài ADB/scrcpy" : "Chưa kết nối Android";
      els.stageAdbDeviceSelect.appendChild(emptyOpt);
      els.btnStageLaunchScrcpy.style.display = "none";
      els.btnStageWebStream.style.display = "none";
      if (els.btnStageEnableTcpip) els.btnStageEnableTcpip.style.display = "none";
      if (els.btnStageUsbReverse) els.btnStageUsbReverse.style.display = "none";
      els.btnStageDisconnectAdb.style.display = "none";
      els.adbDevicesList.innerHTML = '<div class="empty-hint">Chưa có thiết bị Android nào đang bật USB Debugging.</div>';
      if (qrMode === "usb") updateQrAndUrl();
      return;
    }

    devs.forEach(function (d) {
      var opt = document.createElement("option");
      opt.value = d.Serial;
      opt.textContent = "📱 " + d.Model + " (" + d.Transport + " • " + d.ScreenWidth + "×" + d.ScreenHeight + ")";
      els.stageAdbDeviceSelect.appendChild(opt);
    });
    var picked = [prevSerial, st.WebStreamSerial].find(id => devs.some(d => d.Serial === id));
    if (picked) els.stageAdbDeviceSelect.value = picked;

    els.btnStageLaunchScrcpy.style.display = st.ScrcpyAvailable ? "inline-block" : "none";
    els.btnStageWebStream.style.display = st.AdbAvailable ? "inline-block" : "none";
    if (els.btnStageEnableTcpip) {
      els.stageAdbDeviceSelect.onchange = function () {
        var usb = devs.some(function (d) {
          return d.Serial === els.stageAdbDeviceSelect.value && d.Transport === "USB";
        });
        els.btnStageEnableTcpip.style.display = usb ? "inline-block" : "none";
        if (els.btnStageUsbReverse) els.btnStageUsbReverse.style.display = usb ? "inline-block" : "none";
        if (qrMode === "usb") updateQrAndUrl();
      };
      els.stageAdbDeviceSelect.onchange();
    }
    els.btnStageDisconnectAdb.style.display = "inline-block";
    els.btnStageLaunchScrcpy.textContent = st.MirrorRunning ? "⏹ Đóng scrcpy" : "🚀 Mở scrcpy";
    els.btnStageLaunchScrcpy.classList.toggle("btn-accent", !!st.MirrorRunning);
    els.btnStageWebStream.textContent = st.WebStreamConnecting ? "⏹ Dừng kết nối" : st.WebStreamRunning ? "⏹ Dừng chiếu" : "📺 Chiếu tại đây";

    els.adbDevicesList.innerHTML = "";
    devs.forEach(function (d) {
      var row = document.createElement("div");
      row.className = "file-row";
      row.innerHTML =
        "<div><strong>" + escapeHtml(d.Model) + "</strong> <span class='pin-badge'>" + escapeHtml(d.Transport) + "</span>" +
        "<div class='file-sub mono'>" + escapeHtml(d.Serial) + " • " + escapeHtml(d.State) + "</div></div>" +
        "<div class='row-gap'>" +
        "<button class='btn btn-sm btn-ghost' data-wifi>Bật Wi-Fi 5555</button>" +
        "<button class='btn btn-sm " + (st.MirrorRunning ? "btn-accent" : "btn-primary") + "' data-mirror>" + (st.MirrorRunning ? "⏹ Đóng scrcpy" : "▶ Mở scrcpy") + "</button>" +
        "</div>";
      row.querySelector("[data-wifi]").onclick = function () {
        post("/api/adb/tcpip", { serial: d.Serial }, function (res) {
          toast(res.message || "Đã gửi lệnh tcpip 5555");
        });
      };
      row.querySelector("[data-mirror]").onclick = function () {
        if (st.MirrorRunning) {
          post("/api/adb/scrcpy-stop", {}, function (res) {
            if (res.status) renderAdbStatus(res.status);
            toast("Đã đóng scrcpy.");
          });
          return;
        }
        post("/api/adb/launch", { serial: d.Serial, maxSize: 1280, maxFps: 60, turnScreenOff: els.chkScrcpyOff.checked }, function (res) {
          if (res.status) renderAdbStatus(res.status);
          toast("Đã khởi chạy scrcpy.");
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

  els.ipSelect.onchange = function () { selectedIp = els.ipSelect.value; updateQrAndUrl(); };
  els.btnCopyUrl.onclick = function () {
    if (/^https?:\/\//i.test(els.mobileUrlInput.value)) copyText(els.mobileUrlInput.value, "Đã copy link kết nối điện thoại!");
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
    if (mUrl) mUrl.textContent = url;
    window.NexLayout.openQr();
  };
  var qrModalEl = document.getElementById("qrModal");

  els.btnRotatePin.onclick = function () {
    post("/api/pin/rotate", {}, function () {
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
    post("/api/shortcut/desktop", {}, function () { toast("Đã tạo Shortcut ngoài Desktop!"); });
  };
  if (els.chkFocusWindow) {
    els.chkFocusWindow.onchange = function () { postSettings({ focusWindow: els.chkFocusWindow.checked }); };
  }
  els.btnToggleHttps.onclick = function () {
    var disable = statusData && statusData.httpsRunning;
    post(disable ? "/api/https/disable" : "/api/https/enable", {}, function (res) {
      toast(disable ? "Đã tắt HTTPS LAN." : "HTTPS đã bật trên cổng " + res.httpsPort + ". Quét lại QR để dùng camera.");
      api("/api/info", null, applyStatus);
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
      copyText(url, "🎥 Đã copy link OBS Studio 2 góc quay: " + url);
    };
  }
  if (els.studioModeSelect) {
    els.studioModeSelect.onchange = function () {
      post("/api/studio/mode", { mode: els.studioModeSelect.value }, null, function () {
        if (statusData) els.studioModeSelect.value = statusData.studioMode || "both";
      });
    };
  }
  if (els.btnSaveReplay30s) {
    els.btnSaveReplay30s.onclick = function () {
      post("/api/replay/save", {}, function (res) {
        toast("🎬 Đã lưu Replay: " + res.name + " (" + res.frames + " khung)");
        refreshFiles();
      });
    };
  }
  if (els.chkReplayPrivacy) {
    els.chkReplayPrivacy.onchange = function () {
      var paused = els.chkReplayPrivacy.checked;
      post("/api/replay/config", { privacyPaused: paused }, function () {
        toast(paused ? "🔒 Đã bật Chế độ Riêng tư & xóa buffer 30s!" : "⏪ Đã bật lại Replay Buffer.");
        api("/api/info", null, applyStatus);
      }, function () { els.chkReplayPrivacy.checked = !!statusData?.replay?.privacyPaused; });
    };
  }
  els.btnCopyObsStream.onclick = function () {
    var port = (statusData && statusData.httpPort) ? statusData.httpPort : (location.port || 9876);
    var url = "http://127.0.0.1:" + port + "/stream/phone.mjpeg";
    copyText(url, "Đã copy link MJPEG cho OBS Studio: " + url);
  };
  els.btnMirrorFullscreen.onclick = function () {
    if (els.mirrorViewport.requestFullscreen) els.mirrorViewport.requestFullscreen();
  };
  els.btnMirrorSnapshot.onclick = function () {
    if (!lastMirrorBlob) { toast("Chưa có khung hình điện thoại để chụp."); return; }
    api("/api/snapshot", { method: "POST", body: lastMirrorBlob }, function (res) {
      toast("Đã lưu ảnh chụp vào ReceivedFiles: " + res.name);
    });
  };

  els.sharedDropzone.onclick = function () { els.sharedFileInput.click(); };
  els.sharedFileInput.onchange = function () {
    uploadSharedFiles(els.sharedFileInput.files);
    els.sharedFileInput.value = "";
  };
  els.sharedDropzone.ondragover = function (e) { e.preventDefault(); els.sharedDropzone.classList.add("dragover"); };
  els.sharedDropzone.ondragleave = function () { els.sharedDropzone.classList.remove("dragover"); };
  els.sharedDropzone.ondrop = function (e) {
    e.preventDefault();
    els.sharedDropzone.classList.remove("dragover");
    uploadSharedFiles(e.dataTransfer.files);
  };
  els.btnOpenReceived.onclick = function () { post("/api/open-folder?bucket=received", {}); };
  els.btnOpenShared.onclick = function () { post("/api/open-folder?bucket=shared", {}); };
  document.getElementById("btnOpenUnshared").onclick = function () { post("/api/open-folder?bucket=unshared", {}); };

  els.btnPushClip.onclick = function () {
    sendCommand({ type: "clipboard_push", text: els.clipTextarea.value });
  };
  els.btnCopyClipLocal.onclick = function () {
    copyText(els.clipTextarea.value, "Đã copy!");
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
    var host = hostVal.trim();
    post("/api/adb/connect", { host: host }, function (res) {
      if (res.status) renderAdbStatus(res.status);
      var target = res.status?.Devices?.find(function (d) { return d.Serial === host || d.Serial === host + ":5555"; });
      if (!target) {
        showAdbFeedback(true, "Đã kết nối. Chọn đúng thiết bị rồi bấm Chiếu.");
        return;
      }
      els.stageAdbDeviceSelect.value = target.Serial;
      els.stageAdbDeviceSelect.onchange();
      showAdbFeedback(true, "Đã kết nối " + target.Serial);
      setWebStream(true, target.Serial);
    }, function (err) { showAdbFeedback(false, err.message); });
  }

  els.btnRefreshAdb.onclick = refreshAdb;
  els.btnStageRefreshAdb.onclick = refreshAdb;
  els.btnStagePair.onclick = function () {
    var host = els.stagePairHost.value.trim();
    var code = els.stagePairCode.value.trim();
    showAdbFeedback(true, "Đang ghép đôi với " + host + "...");
    post("/api/adb/pair", { host: host, code: code }, function (res) {
      if (res.status) renderAdbStatus(res.status);
      showAdbFeedback(true, "✓ " + res.message + " — Kiểm tra IP:Cổng ở bước 2 rồi bấm '⚡ Kết nối'!");
      setTimeout(refreshAdb, 900);
    }, function (err) { showAdbFeedback(false, err.message); });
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
    if (!payload.serial) {
      toast("Chưa thấy điện thoại Android kết nối ADB.");
      return;
    }
    if (ws && ws.readyState === 1 && payload.kind !== "text" && payload.kind !== "url") {
      payload.type = "adb_input";
      sendCommand(payload);
    } else {
      post("/api/adb/input", payload, function () {
        if (payload.kind === "text" && els.adbTextInput.value === payload.text) els.adbTextInput.value = "";
        if (payload.kind === "url") toast("Đã gửi lệnh mở link trên Điện thoại!");
      });
    }
  }

  function triggerInstallAdb() {
    post("/api/adb/install", {}, function (res) {
      if (res.status) renderAdbStatus(res.status);
      toast("Đang tải ADB + scrcpy chính chủ từ GitHub...");
    });
  }

  els.btnStageInstallAdb.onclick = triggerInstallAdb;
  els.btnTabInstallAdb.onclick = triggerInstallAdb;

  els.btnStageLaunchScrcpy.onclick = function () {
    if (adbStatusCache && adbStatusCache.MirrorRunning) {
      post("/api/adb/scrcpy-stop", {}, function (res) {
        if (res.status) renderAdbStatus(res.status);
        toast("Đã đóng cửa sổ điều khiển!");
      });
      return;
    }
    var serial = els.stageAdbDeviceSelect.value || "";
    post("/api/adb/launch", { serial: serial, maxSize: 1280, maxFps: 60, turnScreenOff: els.chkScrcpyOff.checked }, function (res) {
      if (res.status) renderAdbStatus(res.status);
      toast("Đã khởi chạy scrcpy.");
    });
  };

  function setWebStream(active, serial) {
    if (active && !serial) return toast("Hãy chọn thiết bị Android.");
    post("/api/adb/web-stream", { active: active, serial: serial }, function (res) {
      if (res.status) renderAdbStatus(res.status);
      if (active && !res.status?.WebStreamConnecting && !res.status?.WebStreamRunning) {
        var error = res.status?.LastMessage || "Chưa nhận được hình từ Android.";
        clearPhoneMirrorCanvas(error);
        return toast(error);
      }
      if (!active) clearPhoneMirrorCanvas("Đã dừng chiếu điện thoại");
      if (!active || !res.status.WebStreamRunning) toast(active ? "Đang chờ hình từ Android..." : "Đã dừng chiếu Web ADB.");
    });
  }

  els.btnStageWebStream.onclick = function () {
    var active = adbStatusCache?.WebStreamRunning || adbStatusCache?.WebStreamConnecting;
    setWebStream(!active, els.stageAdbDeviceSelect.value);
  };

  if (els.btnStageUsbReverse) {
    els.btnStageUsbReverse.onclick = function () {
      var serial = els.stageAdbDeviceSelect.value || "";
      post("/api/adb/usb-reverse", { serial: serial }, function (res) {
        if (res.status) renderAdbStatus(res.status);
        toast(res.message || "Đã kích hoạt cầu nối USB!");
        qrMode = "usb";
        document.querySelectorAll("[data-qrmode]").forEach(function (x) { x.classList.toggle("active", x.getAttribute("data-qrmode") === "usb"); });
        window.NexLayout.showPairing();
        updateQrAndUrl();
      });
    };
  }

  if (els.btnVirtualDisplayHelp) {
    els.btnVirtualDisplayHelp.onclick = function () {
      post("/api/display/settings", {}, function () {
        toast("Đã mở Display Settings Windows — nếu dùng màn hình ảo VDD (Parsec/IddSample), chọn Extend rồi đổi Màn hình #2 ở ô bên dưới!");
      });
    };
  }

  if (els.btnToggleMotionCam) {
    els.btnToggleMotionCam.onclick = function () {
      post("/api/cam/motion", {}, function (res) {
        toast(res.enabled ? "Đã bật cảnh báo chuyển động." : "Đã tắt cảnh báo chuyển động.");
      });
    };
  }

  if (els.chkAutoPhotoClip) {
    els.chkAutoPhotoClip.onchange = function () {
      var enabled = els.chkAutoPhotoClip.checked;
      post("/api/adb/photo-sync", { enabled: enabled }, function (res) {
        toast(res.autoPhotoClip ? "📸 Đã bật đồng bộ ảnh." : "Đã tắt đồng bộ ảnh.");
      }, function () { els.chkAutoPhotoClip.checked = statusData?.autoPhotoClip ?? !enabled; });
    };
  }

  function sendTeleprompter(running) {
    post("/api/teleprompter", {
      text: els.teleprompterText.value,
      speed: Number(els.teleprompterSpeed.value || 40),
      running: running
    }, function () {
      toast(running ? "📜 Đang chạy Máy Nhắc Chữ lên Điện thoại!" : "Đã dừng Máy Nhắc Chữ.");
    });
  }
  if (els.btnTeleprompterStart) els.btnTeleprompterStart.onclick = function () { sendTeleprompter(true); };
  if (els.btnTeleprompterStop) els.btnTeleprompterStop.onclick = function () { sendTeleprompter(false); };

  if (els.btnStageEnableTcpip) {
    els.btnStageEnableTcpip.onclick = function () {
      var serial = els.stageAdbDeviceSelect.value || "";
      post("/api/adb/tcpip", { serial: serial }, function (res) {
        if (res.status) renderAdbStatus(res.status);
        toast(res.message || "Đã mở cổng ADB 5555 cho Hotspot/Wi-Fi!");
      });
    };
  }

  els.btnStageDisconnectAdb.onclick = function () {
    var serial = els.stageAdbDeviceSelect.value || "";
    forceShowWireless = false;
    post("/api/adb/disconnect", { serial: serial }, function (res) {
      clearPhoneMirrorCanvas("Đã thoát chế độ điều khiển điện thoại");
      if (res.status) renderAdbStatus(res.status);
      toast(res.message || "Đã ngắt kết nối thiết bị!");
    });
  };

  els.btnToggleWirelessPanel.onclick = function () {
    forceShowWireless = !forceShowWireless;
    if (adbStatusCache) renderAdbStatus(adbStatusCache);
  };

  (function setupPhoneCanvasControl() {
    var downPos = null;
    var downPx = null;

    function normCanvasPos(clientX, clientY) {
      var rect = els.phoneMirrorCanvas.getBoundingClientRect();
      if (!rect.width || !rect.height) return null;
      var x = Math.max(0, Math.min(1, (clientX - rect.left) / rect.width));
      var y = Math.max(0, Math.min(1, (clientY - rect.top) / rect.height));
      // CSS applies rotation first, then reflects the rotated image.
      if (mirrorFlip) x = 1 - x;
      if (mirrorRot === 90) return { x: y, y: 1 - x };
      if (mirrorRot === 180) return { x: 1 - x, y: 1 - y };
      if (mirrorRot === 270) return { x: 1 - y, y: x };
      return { x: x, y: y };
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
      downPx = { x: e.clientX, y: e.clientY, serial: els.stageAdbDeviceSelect.value, epoch: mirrorEpoch };
    });

    els.phoneMirrorCanvas.addEventListener("mouseup", function (e) {
      if (!downPos || !downPx) return;
      if (downPx.epoch !== mirrorEpoch || downPx.serial !== els.stageAdbDeviceSelect.value ||
          (adbStatusCache?.WebStreamSerial && downPx.serial !== adbStatusCache.WebStreamSerial)) {
        downPos = null;
        return toast("Thiết bị đã thay đổi. Hãy chọn đúng điện thoại đang chiếu.");
      }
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
  };
  els.btnAdbOpenUrl.onclick = function () {
    if (!els.adbTextInput.value) return;
    sendAdbInput({ kind: "url", url: els.adbTextInput.value });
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
        sendCommand({ type: "deck_exec", id: b.Id });
      };
      tile.querySelector(".d-del").onclick = function (e) {
        e.stopPropagation();
        if (!confirm("Xóa nút “" + b.Label + "” khỏi Deck?")) return;
        api("/api/deck?id=" + encodeURIComponent(b.Id), { method: "DELETE" }, function (res) {
          if (res.buttons) { deckButtons = res.buttons; renderDeckStudio(); }
        });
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
            post("/api/adb/notif/open", { package: n.PackageName, serial: els.stageAdbDeviceSelect.value }, function () {
              toast("Đã gửi yêu cầu mở " + (n.AppLabel || n.PackageName) + " trên Điện thoại!");
            });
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
    post("/api/deck/save", payload, function (res) {
      if (res.buttons) { deckButtons = res.buttons; renderDeckStudio(); }
      if (els.deckNewLabel.value === payload.Label) els.deckNewLabel.value = "";
      if (els.deckNewValue.value === payload.ActionValue) els.deckNewValue.value = "";
      toast("Đã thêm nút vào " + payload.Profile + "!");
    });
  };

  els.btnDeckReset.onclick = function () {
    if (!confirm("Khôi phục Deck mặc định? Các nút tự tạo và chỉnh sửa trên mọi hồ sơ sẽ bị thay thế.")) return;
    post("/api/deck/reset", {}, function (res) {
      if (res.buttons) { deckButtons = res.buttons; renderDeckStudio(); }
      toast("Đã khôi phục Stream Deck mặc định!");
    });
  };

  els.btnNotifOpenPhone.onclick = function () {
    var serial = els.stageAdbDeviceSelect.value || "";
    post("/api/adb/launch", { serial: serial, maxSize: 1280, maxFps: 60, turnScreenOff: els.chkScrcpyOff.checked }, function (res) {
      if (res.status) renderAdbStatus(res.status);
      toast("Đã khởi chạy scrcpy.");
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
    post("/api/edge/config", {
      enabled: enabled,
      edge: els.edgeSideSelect.value || "right",
      serial: els.stageAdbDeviceSelect.value
    }, function (res) {
      toast(res.enabled ? ("Đã bật chuyển chuột (" + res.edge + "). Nhấn Esc để quay lại.") : "Đã tắt chuyển chuột.");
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
    post("/api/power/config", { keepAwake: els.chkKeepAwake.checked }, applyStatus, function () {
      els.chkKeepAwake.checked = !!statusData?.keepAwake;
    });
  };
  els.chkProximityLock.onchange = function () {
    post("/api/power/config", { proximityLock: els.chkProximityLock.checked }, applyStatus, function () {
      els.chkProximityLock.checked = !!statusData?.proximityLock;
    });
  };

  function runOcr(target) {
    toast("Đang quét chữ (" + target + ")...");
    post("/api/ocr/scan", { target: target, copyToClipboard: true }, function (res) {
      if (res.text) {
        els.ocrResultText.value = res.text;
        toast("Đã tách chữ!");
      } else {
        toast(res.error || "Không tìm thấy chữ nào trong khung hình.");
      }
    });
  }

  function refreshAiModels() {
    api("/api/ai/status", null, function (st) {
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
    post("/api/ai/ask", { model: model, prompt: promptText, context: els.ocrResultText.value }, function (res) {
      els.aiAnswerText.value = res.answer || "";
    }, function (err) { els.aiAnswerText.value = err.message; });
  }

  els.btnOcrLaptop.onclick = function () { runOcr("laptop"); };
  els.btnOcrPhone.onclick = function () { runOcr("phone"); };
  els.btnOcrCopy.onclick = function () {
    copyText(els.ocrResultText.value, "Đã copy!");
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
      els.btnTunnelToggle.textContent = "⏹ Tắt kết nối từ xa";
    } else if (!t.available) {
      els.tunnelStatusLabel.style.color = "";
      els.tunnelStatusLabel.textContent = "🌐 Chưa có cloudflared.exe";
      els.btnTunnelToggle.disabled = false;
      els.btnTunnelToggle.textContent = "⬇ Cài và bật";
    } else if (t.error) {
      els.tunnelStatusLabel.style.color = "#fda4af";
      els.tunnelStatusLabel.textContent = "⚠️ " + (t.message || "Không kết nối được từ xa");
      els.btnTunnelToggle.disabled = false;
      els.btnTunnelToggle.textContent = "🌐 Thử bật lại";
    } else {
      els.tunnelStatusLabel.style.color = "";
      els.tunnelStatusLabel.textContent = "🌐 Kết nối từ xa đang tắt";
      els.btnTunnelToggle.disabled = false;
      els.btnTunnelToggle.textContent = "🌐 Bật kết nối từ xa";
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
      post("/api/tunnel/stop", {}, function (res) {
        if (statusData) statusData.tunnel = res.tunnel;
        renderTunnelStatus(res.tunnel);
        updateQrAndUrl();
        toast("Đã tắt kết nối từ xa.");
      });
    } else if (!t || !t.available) {
      toast("Đang tải cloudflared.exe (~30MB)...");
      post("/api/tunnel/install", {}, function (res) {
        if (res.tunnel) renderTunnelStatus(res.tunnel);
      });
    } else {
      toast("Đang bật kết nối từ xa và yêu cầu PIN…");
      post("/api/tunnel/start", {}, function (res) {
        if (statusData) statusData.tunnel = res.tunnel;
        renderTunnelStatus(res.tunnel);
        qrMode = "tunnel";
        document.querySelectorAll("[data-qrmode]").forEach(function (x) { x.classList.toggle("active", x.getAttribute("data-qrmode") === "tunnel"); });
        window.NexLayout.showPairing();
        updateQrAndUrl();
      });
    }
  };

  els.btnPanicReset.onclick = function () {
    post("/api/security/panic", {}, function (res) {
      toast("🚨 Đã ngắt " + (res.kicked || 0) + " thiết bị & đổi sang PIN mới: " + (res.pin || ""));
    });
  };

  document.querySelectorAll("[data-pwr]").forEach(function (b) {
    b.onclick = function () {
      var act = b.getAttribute("data-pwr");
      if (!/^\d+$/.test(b.dataset.mins)) return toast("Thời gian không hợp lệ.");
      var mins = Number(b.dataset.mins);
      if (!confirm("Xác nhận " + b.textContent.trim() + "?")) return;
      post("/api/power/timer", { action: act, minutes: mins, confirmed: true }, function () {
        toast(mins > 0 ? ("⏰ Đã hẹn giờ " + act + " sau " + mins + " phút") : ("PC đã nhận lệnh " + act));
      });
    };
  });

  function cancelPowerTimer() {
    post("/api/power/timer", { cancel: true }, function () { toast("Đã hủy hẹn giờ nguồn!"); });
  }
  els.btnCancelPowerTimer.onclick = cancelPowerTimer;
  els.powerTimerPill.onclick = cancelPowerTimer;

  var adbPoll = setInterval(refreshAdb, 5000);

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
    api("/api/display/windows", null, function (data) {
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
      post("/api/display/mode", { mode: "mirror", action: "stop_extend" }, function (res) {
        if (res.summary) toast(res.summary);
        if (res.extended) applyExtendedStatus(res.extended);
      });
    };
  }
  if (els.btnModeExtend) {
    els.btnModeExtend.onclick = function () {
      post("/api/display/mode", { mode: "extend" }, function (res) {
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
      post("/api/display/pin-window", { hwnd: hwnd }, function (res) {
        toast("📌 Đã ghim độc lập: " + res.title);
        if (res.extended) applyExtendedStatus(res.extended);
      });
    };
  }
  if (els.btnShuttleWin) {
    els.btnShuttleWin.onclick = function () {
      post("/api/display/shuttle", {}, function (res) {
        if (res.summary) toast(res.summary);
        if (res.extended) applyExtendedStatus(res.extended);
      });
    };
  }
  if (els.btnRescueWins) {
    els.btnRescueWins.onclick = function () {
      post("/api/display/rescue", {}, function (res) {
        if (res.summary) toast("🛟 " + res.summary);
        if (res.extended) applyExtendedStatus(res.extended);
      });
    };
  }
  if (els.btnStopExtend) {
    els.btnStopExtend.onclick = function () {
      post("/api/display/mode", { mode: "mirror", action: "stop_extend" }, function (res) {
        if (res.summary) toast("⏹ " + res.summary);
        if (res.extended) applyExtendedStatus(res.extended);
      });
    };
  }

  var settingsFields = {
    StartWithWindows: els.chkSetStartWithWin, SilentTrayStartup: els.chkSetSilentTray,
    AutoStartHttps: els.chkSetAutoHttps, HttpPort: els.numSetHttpPort,
    KeepFixedPin: els.chkSetKeepFixedPin, FixedPin: els.txtSetFixedPin,
    ProximityDelaySec: els.numSetProxDelay, ReplayEnabled: els.chkSetReplayEnabled,
    ReplayMaxMb: els.selSetReplayMb, CustomFilesRoot: els.txtSetFilesRoot
  };

  var exitButton = document.getElementById("btnExitApp");
  var exitDialog = document.getElementById("exitDialog");
  var exitTimer, stopped = false;

  function fieldChanged(field) {
    var value = field.type === "checkbox" ? field.checked : field.value;
    return field.dataset.saved !== undefined && String(value) !== field.dataset.saved;
  }

  function showChanges() {
    var changed = Object.values(settingsFields).some(fieldChanged);
    document.getElementById("settingsDirty").hidden = !changed;
    return changed;
  }
  document.getElementById("tab-settings").addEventListener("input", showChanges);

  exitButton.onclick = function () {
    var count = Number(els.metricClients.textContent);
    var notes = [count ? "Sẽ ngắt kết nối với " + count + " thiết bị." : "NexLink sẽ dừng chạy nền."];
    if (showChanges()) notes.push("Các thay đổi chưa lưu sẽ bị mất.");
    if (clipDirty) notes.push("Bản nháp bộ nhớ tạm sẽ bị mất.");
    if (document.querySelector('.transfer-queue [data-state="sending"], .transfer-queue [data-state="waiting"]'))
      notes.push("Quá trình gửi tệp sẽ bị gián đoạn.");
    document.getElementById("exitDetail").textContent = notes.join("\n");
    exitDialog.showModal();
  };
  document.getElementById("cancelExit").onclick = function () { exitDialog.close(); };
  document.getElementById("confirmExit").onclick = function () {
    exitDialog.close();
    if (!sendCommand({ type: "app_exit", confirmed: true })) return;
    exitButton.disabled = true;
    exitTimer = setTimeout(function () {
      resetExit();
      toast("Chưa nhận được xác nhận thoát. Hãy kiểm tra khay hệ thống.");
    }, 5000);
  };

  function resetExit() {
    clearTimeout(exitTimer);
    exitTimer = null;
    exitButton.disabled = false;
  }

  function finishExit() {
    if (stopped) return;
    stopped = true;
    clearTimeout(exitTimer);
    clearInterval(adbPoll);
    exitDialog.close();
    qrModalEl.close();
    document.querySelector(".app-shell").hidden = true;
    els.toastContainer.hidden = true;
    document.getElementById("appStopped").hidden = false;
    if (exitTimer) window.close();
  }

  function renderAppSettings(cfg, receivedDir, sharedDir, dataDir, force) {
    if (!cfg) return;
    Object.keys(settingsFields).forEach(function (key) {
      var field = settingsFields[key];
      if (!field || !(key in cfg)) return;
      var prop = field.type === "checkbox" ? "checked" : "value";
      if (!force && fieldChanged(field)) return;
      if (key === "ReplayMaxMb" && !Array.from(field.options).some(o => o.value === String(cfg[key]))) {
        field.add(new Option(cfg[key] + " MB", cfg[key]));
      }
      field[prop] = cfg[key] ?? "";
      field.dataset.saved = String(field[prop]);
    });
    showChanges();
    if (els.setEffectiveDirs) {
      var parts = [];
      if (dataDir) parts.push("Cấu hình: " + dataDir + "\\AppSettings.json");
      if (receivedDir) parts.push("Nhận: " + receivedDir);
      if (sharedDir) parts.push("Chia sẻ: " + sharedDir);
      if (parts.length) els.setEffectiveDirs.textContent = parts.join("\n");
    }
  }

  function loadAppSettings() {
    api("/api/app-settings", null, function (res) {
      renderAppSettings(res.settings, res.receivedDir, res.sharedDir, res.dataDir);
    });
  }

  if (els.btnSaveAppSettings) {
    els.btnSaveAppSettings.onclick = function () {
      if (!Object.values(settingsFields).every(field => field.reportValidity())) return;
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
      post("/api/app-settings", payload, function (res) {
        renderAppSettings(res.settings, res.receivedDir, res.sharedDir, "", true);
        toast("✅ Đã lưu thay đổi.");
        refreshFiles();
      });
    };
  }

  if (els.btnResetAppSettings) {
    els.btnResetAppSettings.onclick = function () {
      if (!confirm("Đặt lại cấu hình kết nối, PIN, khởi động, quyền riêng tư, màn hình và thư mục về mặc định? Tệp hiện có vẫn ở thư mục cũ.")) return;
      post("/api/app-settings/reset", {}, function (res) {
        renderAppSettings(res.settings, res.receivedDir, res.sharedDir, "", true);
        toast("↺ Đã khôi phục mặc định.");
        refreshFiles();
      });
    };
  }

  connectWs();
  refreshFiles();
  refreshAdb();
  refreshAiModels();
  refreshOpenWindows();
})();
