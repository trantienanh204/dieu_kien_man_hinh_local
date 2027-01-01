(function () {
  "use strict";

  var params = new URLSearchParams(location.search);
  var connectMode = params.get("mode") || "";
  var pin = params.get("pin") || "";
  try { localStorage.removeItem("nexlink_pin"); } catch (e) {}
  if (params.has("pin") && window.history && window.history.replaceState) {
    try {
      var cleanUrl = location.pathname + (connectMode ? ("?mode=" + encodeURIComponent(connectMode)) : "");
      window.history.replaceState({}, document.title, cleanUrl);
    } catch (e) {}
  }
  var isReadOnly = false;
  var ws = null;
  var reconnectTimer = null;
  var session = 0;
  var pendingCommands = new Map();
  var nextCommandId = 0;
  var deviceKey;
  try { deviceKey = localStorage.getItem("nexlink_device_key"); } catch (e) {}
  if (!/^[a-f0-9]{32}$/.test(deviceKey)) {
    deviceKey = Array.from(crypto.getRandomValues(new Uint8Array(16)), function (b) {
      return b.toString(16).padStart(2, "0");
    }).join("");
    try { localStorage.setItem("nexlink_device_key", deviceKey); } catch (e) {}
  }
  var activeMode = "screen";
  var dragMode = false;
  var hudCollapsed = false;
  var currentMonitor = 0;
  var monitorCount = 1;
  var pcFrameCount = 0;
  var pcFpsTimer = Date.now();
  var lastFrameTs = 0;
  var lastRtt = -1, lastPong = 0;
  var currentLatencyText = "-- ms";
  var currentFpsText = "0 fps";
  var immersiveFs = false;
  var castStream = null;
  var castTimer = null;
  var castSessionSeq = 0;
  var resetGamepadState = function () {};
  var endDrawing, resetTablet, cancelScreenTouch;
  var manualDisconnected = false;
  var wantsAudio = false;
  var audioCtx = null;
  var audioNextTime = 0;
  var deckButtons = [];
  var autoDeckMode = true;
  var activeAppProfile = "Default";
  var manualDeckProfile = "Default";
  var tabletFullScreen = false;
  var authRejected = false;
  var zoomScale = 1.0;
  var panX = 0;
  var panY = 0;
  var followCursor = false;
  var scrollMode = false;
  var cursorNormX = 0.5;
  var cursorNormY = 0.5;
  var hasCursorPos = false;
  var cursorFadeTimer = null;
  var focusWindow = false;
  var keepAwake = false;
  var onScreenTrackpad = false;
  var activeVoiceRec = null;

  var els = {
    shell: document.querySelector(".mobile-shell"),
    frameWait: document.getElementById("frameWait"),
    mSessionCode: document.getElementById("mSessionCode"),
    mVersion: document.getElementById("mVersion"),
    mReplayStatus: document.getElementById("mReplayStatus"),
    btnMoreModes: document.getElementById("btnMoreModes"),
    moreModes: document.getElementById("moreModes"),
    mobileClipNotice: document.getElementById("mobileClipNotice"),
    mobileClipPreview: document.getElementById("mobileClipPreview"),
    btnPreviewClip: document.getElementById("btnPreviewClip"),
    photoOcrStatus: document.getElementById("photoOcrStatus"),
    pinOverlay: document.getElementById("pinOverlay"),
    pinInput: document.getElementById("pinInput"),
    pinPromptText: document.getElementById("pinPromptText"),
    btnPinSubmit: document.getElementById("btnPinSubmit"),
    hudTop: document.getElementById("hudTop"),
    bottomDock: document.getElementById("bottomDock"),
    screenToolbar: document.getElementById("screenToolbar"),
    btnHudCollapse: document.getElementById("btnHudCollapse"),
    btnHudExpand: document.getElementById("btnHudExpand"),
    fsHudBar: document.getElementById("fsHudBar"),
    fsWsDot: document.getElementById("fsWsDot"),
    fsStatText: document.getElementById("fsStatText"),
    fsTrackpadBtn: document.getElementById("fsTrackpadBtn"),
    fsScrollBtn: document.getElementById("fsScrollBtn"),
    fsKbdBtn: document.getElementById("fsKbdBtn"),
    fsZoomBtn: document.getElementById("fsZoomBtn"),
    fsHideBarBtn: document.getElementById("fsHideBarBtn"),
    fsExitBtn: document.getElementById("fsExitBtn"),
    btnMobileDisconnect: document.getElementById("btnMobileDisconnect"),
    mWsDot: document.getElementById("mWsDot"),
    mStatusText: document.getElementById("mStatusText"),
    mLatencyPill: document.getElementById("mLatencyPill"),
    mFpsPill: document.getElementById("mFpsPill"),
    pcCanvas: document.getElementById("pcCanvas"),
    screenWrap: document.getElementById("screenWrap"),
    remoteCursor: document.getElementById("remoteCursor"),
    edgeScrollStrip: document.getElementById("edgeScrollStrip"),
    touchRipple: document.getElementById("touchRipple"),
    btnToggleKeyboard: document.getElementById("btnToggleKeyboard"),
    kbdDrawer: document.getElementById("kbdDrawer"),
    remoteTextInput: document.getElementById("remoteTextInput"),
    btnSendText: document.getElementById("btnSendText"),
    btnDragMode: document.getElementById("btnDragMode"),
    btnRightClickQuick: document.getElementById("btnRightClickQuick"),
    btnTableSetup: document.getElementById("btnTableSetup"),
    tableProfileDrawer: document.getElementById("tableProfileDrawer"),
    mobExtendStatusText: document.getElementById("mobExtendStatusText"),
    btnMobMirror: document.getElementById("btnMobMirror"),
    btnMobExtend: document.getElementById("btnMobExtend"),
    btnMobStopExtend: document.getElementById("btnMobStopExtend"),
    btnMobShuttle: document.getElementById("btnMobShuttle"),
    btnMobRescue: document.getElementById("btnMobRescue"),
    btnSwitchMonitor: document.getElementById("btnSwitchMonitor"),
    btnMobileFullscreen: document.getElementById("btnMobileFullscreen"),
    btnZoomCycle: document.getElementById("btnZoomCycle"),
    btnFollowCursor: document.getElementById("btnFollowCursor"),
    btnFocusWindow: document.getElementById("btnFocusWindow"),
    btnOnScreenTrackpad: document.getElementById("btnOnScreenTrackpad"),
    btnScrollMode: document.getElementById("btnScrollMode"),
    btnToggleAudio: document.getElementById("btnToggleAudio"),
    btnVoiceCmd: document.getElementById("btnVoiceCmd"),
    btnQuickOcr: document.getElementById("btnQuickOcr"),
    btnMobileAiCopilot: document.getElementById("btnMobileAiCopilot"),
    aiCopilotOverlay: document.getElementById("aiCopilotOverlay"),
    aiCopilotQ: document.getElementById("aiCopilotQ"),
    btnAiCopilotRun: document.getElementById("btnAiCopilotRun"),
    aiCopilotStatus: document.getElementById("aiCopilotStatus"),
    aiCopilotResult: document.getElementById("aiCopilotResult"),
    btnAiCopilotType: document.getElementById("btnAiCopilotType"),
    btnAiCopilotCopy: document.getElementById("btnAiCopilotCopy"),
    btnAiCopilotClose: document.getElementById("btnAiCopilotClose"),
    teleprompterOverlay: document.getElementById("teleprompterOverlay"),
    teleprompterBox: document.getElementById("teleprompterBox"),
    teleprompterBody: document.getElementById("teleprompterBody"),
    teleprompterClose: document.getElementById("teleprompterClose"),
    mPowerTimerPill: document.getElementById("mPowerTimerPill"),
    btnMobileCancelPwr: document.getElementById("btnMobileCancelPwr"),
    mobilePhotoOcrInput: document.getElementById("mobilePhotoOcrInput"),
    btnMobileOpenUrlOnPc: document.getElementById("btnMobileOpenUrlOnPc"),
    mActiveAppPill: document.getElementById("mActiveAppPill"),
    mDeckGrid: document.getElementById("mDeckGrid"),
    tabletCanvas: document.getElementById("tabletCanvas"),
    tabletTitle: document.getElementById("tabletTitle"),
    btnTabletLaserToggle: document.getElementById("btnTabletLaserToggle"),
    btnKeepAwakeMob: document.getElementById("btnKeepAwakeMob"),
    btnTabletZone: document.getElementById("btnTabletZone"),
    btnTabletClear: document.getElementById("btnTabletClear"),
    btnTabletClick: document.getElementById("btnTabletClick"),
    trackpadSurface: document.getElementById("trackpadSurface"),
    tpSensitivity: document.getElementById("tpSensitivity"),
    btnTpLeft: document.getElementById("btnTpLeft"),
    btnTpRight: document.getElementById("btnTpRight"),
    tpTextInput: document.getElementById("tpTextInput"),
    btnTpSendText: document.getElementById("btnTpSendText"),
    httpsWarnBox: document.getElementById("httpsWarnBox"),
    btnCastScreen: document.getElementById("btnCastScreen"),
    btnCastCamBack: document.getElementById("btnCastCamBack"),
    btnCastCamFront: document.getElementById("btnCastCamFront"),
    btnCastStop: document.getElementById("btnCastStop"),
    btnMobileReplay30s: document.getElementById("btnMobileReplay30s"),
    studioModeBtns: document.querySelectorAll("[data-studio-mode]"),
    castVideo: document.getElementById("castVideo"),
    castCanvas: document.getElementById("castCanvas"),
    castStatusText: document.getElementById("castStatusText"),
    mobileUploadInput: document.getElementById("mobileUploadInput"),
    uploadStatus: document.getElementById("uploadStatus"),
    mobileSharedList: document.getElementById("mobileSharedList"),
    mobileClipText: document.getElementById("mobileClipText"),
    btnMobilePushClip: document.getElementById("btnMobilePushClip"),
    btnMobileCopyClip: document.getElementById("btnMobileCopyClip"),
    mToast: document.getElementById("mToast")
  };

  function toast(msg) {
    els.mToast.textContent = msg;
    els.mToast.classList.add("show");
    setTimeout(function () { els.mToast.classList.remove("show"); }, 2400);
  }

  function deviceLabel() {
    var ua = navigator.userAgent || "";
    if (/iPhone/i.test(ua)) return "iPhone";
    if (/iPad/i.test(ua)) return "iPad";
    if (/Android/i.test(ua)) return "Android";
    return "Mobile Web";
  }

  function verifyPinAndConnect(candidatePin) {
    var attempt = ++session;
    clearTimeout(reconnectTimer);
    authRejected = false;
    els.btnPinSubmit.disabled = true;
    fetch("/api/auth", {
      method: "POST",
      headers: { "Content-Type": "application/json" },
      body: JSON.stringify({ pin: candidatePin, mode: connectMode })
    })
      .then(async function (r) {
        var res = await r.json();
        if (attempt !== session) return;
        els.btnPinSubmit.disabled = false;
        if (r.ok && res.ok === true) {
          pin = candidatePin;
          isReadOnly = !!res.readOnly;
          try { localStorage.removeItem("nexlink_pin"); } catch (e) {}
          els.pinOverlay.style.display = "none";
          els.pinInput.value = "";
          applyReadOnlyUi();
          els.shell.inert = false;
          connectWs();
        } else if (res.pinRequired || (!candidatePin && r.status === 401 && !res.locked)) {
          els.pinPromptText.textContent = connectMode.toLowerCase() === "view"
            ? "Quét lại mã Chỉ xem hoặc nhập PIN Chỉ xem trên máy tính"
            : "Nhập mã PIN 4–8 số trên màn hình máy tính";
        } else if (r.status >= 500) {
          throw new Error("HTTP " + r.status);
        } else {
          authRejected = true;
          els.pinOverlay.style.display = "grid";
          els.pinPromptText.textContent = res.locked
            ? ("⛔ " + (res.error || "Tạm khóa do nhập sai nhiều lần!"))
            : "PIN không đúng hoặc đã đổi. Hãy nhập lại.";
        }
      })
      .catch(function () {
        if (attempt !== session) return;
        els.btnPinSubmit.disabled = false;
        els.pinPromptText.textContent = "Không kết nối được. Kiểm tra mạng và NexLink trên máy tính rồi thử lại.";
        els.pinOverlay.style.display = "grid";
      });
  }

  function connectionLost(socket) {
    if (socket !== ws) return;
    ws = null;
    endSessionMedia();
    lastRtt = -1;
    currentLatencyText = "-- ms";
    currentFpsText = "0 fps";
    frameTimes.length = 0;
    syncStatText();
    streamPaused = false;
    waitForFrame(false);
    els.mSessionCode.textContent = "";
    renderReplay(null);
    clearTimeout(reconnectTimer);
    els.mWsDot.classList.add("off");
    if (els.fsWsDot) els.fsWsDot.classList.add("off");
    if (manualDisconnected || authRejected) {
      els.mStatusText.textContent = authRejected ? "Cần nhập lại mã PIN" : "Đã ngắt kết nối";
      return;
    }
    els.mStatusText.textContent = "Mất kết nối, đang thử lại...";
    reconnectTimer = setTimeout(function () {
      if (!manualDisconnected && !authRejected && !ws) connectWs();
    }, 1800);
  }

  function connectWs() {
    clearTimeout(reconnectTimer);
    manualDisconnected = false;
    authRejected = false;
    waitForFrame(true);
    var proto = location.protocol === "https:" ? "wss://" : "ws://";
    var modePart = connectMode ? ("&mode=" + encodeURIComponent(connectMode)) : "";
    var url = proto + location.host + "/ws?role=mobile&device=" + encodeURIComponent(deviceLabel()) + "&deviceKey=" + deviceKey + "&pin=" + encodeURIComponent(pin) + modePart;
    var socket = ws = new WebSocket(url);
    ws.binaryType = "arraybuffer";

    ws.onopen = function () {
      if (socket !== ws) return;
      lastPong = performance.now();
      els.mWsDot.classList.remove("off");
      if (els.fsWsDot) els.fsWsDot.classList.remove("off");
      els.mStatusText.textContent = "Đang kết nối…";
      sendWs({ type: "stream_pref", wantsStream: activeMode === "screen" });
      if (activeMode === "screen") sendWs({ type: "request_keyframe" });
      sendWs({ type: "audio_pref", wantsAudio: wantsAudio });
      updateScreenWakeLock();
      if (!isReadOnly) refreshSharedFiles();
    };

    ws.onclose = function () { connectionLost(socket); };

    ws.onmessage = function (ev) {
      if (socket !== ws || socket.readyState !== 1 || manualDisconnected || authRejected) return;
      if (typeof ev.data === "string") {
        var msg = JSON.parse(ev.data);
        if (msg.type === "auth_error") {
          disconnectSession("PIN sai hoặc đã đổi trên máy tính. Hãy nhập PIN mới.");
          return;
        }
        if (msg.type === "app_exiting") {
          disconnectSession("NexLink đã thoát trên máy tính. Mở lại ứng dụng rồi quét QR mới.");
          return;
        }
        if (msg.type === "kicked") {
          disconnectSession(msg.reason || "Máy tính đã ngắt kết nối.");
          return;
        }
        if (msg.type === "command_result") {
          if (msg.command === "laser_move" && !msg.ok) endDrawing();
          var pending = pendingCommands.get(msg.requestId);
          if (!pending || pending.type !== msg.command) {
            if (msg.ok === false) toast(msg.error || "Máy chủ từ chối lệnh.");
            return;
          }
          pendingCommands.delete(msg.requestId);
          clearTimeout(pending.timeout);
          if (msg.ok !== true) toast(msg.error || "Máy chủ từ chối lệnh.");
          else if (pending.done) pending.done();
          return;
        }
        if (msg.type === "welcome") {
          var wasReadOnly = isReadOnly;
          isReadOnly = !!msg.readOnly;
          if (wasReadOnly !== isReadOnly) {
            waitForFrame(true);
            sendWs({ type: "request_keyframe" });
          }
          applyReadOnlyUi();
          els.mSessionCode.textContent = msg.sessionCode ? "Phiên " + msg.sessionCode : "";
          if (wasReadOnly && !isReadOnly) refreshSharedFiles();
          handleTeleprompterMsg(msg.status?.teleprompter || {});
          syncMobileServerStatus(msg.status);
          if (msg.status && msg.status.studioMode) setStudioModeUi(msg.status.studioMode);
          if (msg.status && msg.status.extended) renderMobileExtended(msg.status.extended);
          if (msg.tableProfile) applyTableProfileUi(msg.tableProfile);
          else applySavedLocalTableProfile();
          if (isReadOnly) return;
          if (typeof msg.clipboard === "string") syncClipboard(msg.clipboard);
          if (msg.deckButtons) { deckButtons = msg.deckButtons; renderMobileDeck(); }
          if (msg.activeWindow) {
            activeAppProfile = msg.activeWindow.Profile || "Default";
            els.mActiveAppPill.textContent = "App: " + (msg.activeWindow.ProcessName || "Default");
            renderMobileDeck();
          }
        } else if (msg.type === "power_timer") {
          renderPowerTimer(msg);
        } else if (msg.type === "deck_updated") {
          deckButtons = msg.buttons || [];
          renderMobileDeck();
        } else if (msg.type === "active_app") {
          if (msg.window) {
            activeAppProfile = msg.window.Profile || "Default";
            els.mActiveAppPill.textContent = (msg.window.ProcessName || "PC") + " (" + activeAppProfile + ")";
            if (autoDeckMode) renderMobileDeck();
          }
        } else if (msg.type === "pong") {
          lastPong = performance.now();
          lastRtt = Math.max(0, Math.round(lastPong - msg.t));
          currentLatencyText = (lastRtt < 80 ? "Tốt" : lastRtt < 180 ? "Khá" : "Chậm") + " · " + lastRtt + " ms";
          syncStatText();
        } else if (msg.type === "cursor") {
          cursorNormX = msg.x;
          cursorNormY = msg.y;
          hasCursorPos = true;
          updateRemoteCursor();
          if (followCursor && zoomScale > 1.05 && els.pcCanvas.offsetWidth > 0) {
            panX = (0.5 - msg.x) * (els.pcCanvas.offsetWidth * zoomScale);
            panY = (0.5 - msg.y) * (els.pcCanvas.offsetHeight * zoomScale);
            applyCanvasTransform();
          }
        } else if (msg.type === "clipboard_update") {
          syncClipboard(msg.text || "");
        } else if (msg.type === "ocr_result") {
          if (isReadOnly) return;
          if (msg.text) {
            syncClipboard(msg.text);
            toast("Đã quét chữ. Xem trong Bộ nhớ tạm.");
          } else {
            toast(msg.error || "Không tìm thấy chữ trên màn hình PC.");
          }
        } else if (msg.type === "files_updated") {
          refreshSharedFiles();
        } else if (msg.type === "ai_copilot_result") {
          if (els.aiCopilotStatus) {
            els.aiCopilotStatus.textContent = msg.ok
              ? ("✓ Hoàn tất" + (msg.model ? (" (" + msg.model + ")") : ""))
              : ("⚠️ " + (msg.error || "Lỗi AI"));
          }
          if (els.aiCopilotResult) els.aiCopilotResult.value = msg.answer || msg.ocr || "";
        } else if (msg.type === "voice_intent_result") {
          if (msg.needsConfirm && msg.pendingId) {
            if (confirm("Xác nhận thực hiện lệnh AI?\n" + (msg.summary || ""))) {
              sendAction({ type: "voice_intent", text: msg.spoken || "", pendingId: msg.pendingId, confirmed: true });
            } else {
              toast("Đã hủy lệnh AI.");
            }
          } else {
            toast((msg.ok ? "✅ " : "⚠️ ") + (msg.summary || ""));
          }
        } else if (msg.type === "status") {
          syncMobileServerStatus(msg.status);
          if (msg.status && msg.status.extended) renderMobileExtended(msg.status.extended);
        } else if (msg.type === "extended_notice") {
          if (msg.message) toast(msg.message);
        } else if (msg.type === "teleprompter") {
          handleTeleprompterMsg(msg);
        } else if (msg.type === "studio_mode") {
          setStudioModeUi(msg.mode || "both");
        } else if (msg.type === "replay_status") {
          renderReplay(msg);
        } else if (msg.type === "replay_saved") {
          toast(msg.ok ? ("🎬 Đã lưu video " + msg.name) : ("⚠️ " + (msg.error || "Chưa có hình để lưu.")));
        }
        return;
      }

      var buf = new Uint8Array(ev.data);
      if (streamPaused && (buf[0] === 0x01 || buf[0] === 0x04)) return;
      if (buf.length > 9 && buf[0] === 0x01) {
        renderLaptopFrame(buf.subarray(9));
      } else if (buf.length > 13 && buf[0] === 0x04) {
        renderLaptopTile(buf);
      } else if (buf.length > 5 && buf[0] === 0x03 && wantsAudio) {
        playPcAudioPacket(buf);
      }
    };
  }

  function sendWs(obj) {
    if (!ws || ws.readyState !== 1 || authRejected || manualDisconnected) return false;
    if (isReadOnly && !["stream_pref", "audio_pref", "ping", "request_keyframe"].includes(obj.type)) return false;
    try {
      ws.send(JSON.stringify(obj));
      return true;
    } catch (err) { return false; }
  }

  function sendAction(obj) {
    if (sendWs(obj)) return true;
    toast(isReadOnly ? "Phiên này chỉ có quyền xem." : "Mất kết nối, chưa gửi lệnh.");
    return false;
  }

  function sendCommand(obj, done) {
    obj.requestId = String(++nextCommandId);
    var timeout = setTimeout(function () {
      pendingCommands.delete(obj.requestId);
      toast("Máy tính chưa xác nhận. Kiểm tra trước khi gửi lại.");
    }, 15000);
    pendingCommands.set(obj.requestId, { type: obj.type, done: done, timeout: timeout });
    if (!sendAction(obj)) {
      clearTimeout(timeout);
      pendingCommands.delete(obj.requestId);
    }
  }

  function renderPowerTimer(msg) {
    if (msg.remainingSeconds > 0) {
      var mm = Math.floor(msg.remainingSeconds / 60);
      var ss = msg.remainingSeconds % 60;
      els.mPowerTimerPill.style.display = "inline-block";
      els.btnMobileCancelPwr.style.display = "inline-block";
      els.mPowerTimerPill.textContent = (msg.action || "sleep").toUpperCase() + " " + mm + ":" + (ss < 10 ? "0" + ss : ss);
    } else {
      els.mPowerTimerPill.style.display = "none";
      els.btnMobileCancelPwr.style.display = "none";
    }
  }

  function releaseControls() {
    endDrawing();
    cancelScreenTouch();
    if (activeMode === "gamepad") resetGamepadState();
  }

  function endSessionMedia() {
    releaseControls();
    stopCast();
    stopTeleprompterUi();
    if (activeVoiceRec) {
      try { activeVoiceRec.abort(); } catch (e) {}
      activeVoiceRec = null;
      els.btnVoiceCmd.classList.remove("active");
      els.btnVoiceCmd.textContent = "🎙️ Nói";
    }
    if (pendingCommands.size) toast("Mất kết nối trước khi Laptop xác nhận lệnh.");
    pendingCommands.forEach(function (p) { clearTimeout(p.timeout); });
    pendingCommands.clear();
  }

  function syncStatText() {
    els.mLatencyPill.textContent = currentLatencyText;
    els.mFpsPill.textContent = currentFpsText;
    if (els.fsStatText) els.fsStatText.textContent = currentLatencyText + " • " + currentFpsText;
  }

  var frameTimes = [];

  function recordFrameFps() {
    var now = Date.now();
    lastFrameTs = now;
    frameTimes.push(now);
    while (frameTimes.length > 0 && frameTimes[0] < now - 1000) {
      frameTimes.shift();
    }
    var n = frameTimes.length;
    if (now - pcFpsTimer >= 450) {
      currentFpsText = n + " fps";
      pcFpsTimer = now;
      syncStatText();
    }
  }

  function fitCanvasToWrap() {
    var c = els.pcCanvas;
    var wrap = els.screenWrap;
    if (!c || !wrap || !c.width || !c.height) return;
    var wrapW = wrap.clientWidth;
    var wrapH = wrap.clientHeight;
    if (wrapW <= 10 || wrapH <= 10) return;
    var scale = Math.min(wrapW / c.width, wrapH / c.height);
    var fitW = Math.max(1, Math.floor(c.width * scale));
    var fitH = Math.max(1, Math.floor(c.height * scale));
    c.style.width = fitW + "px";
    c.style.height = fitH + "px";
    updateRemoteCursor();
  }

  setInterval(function () {
    if (ws && ws.readyState === 1) {
      var now = performance.now();
      if (!document.hidden && now - lastPong > 12000) {
        var stalled = ws;
        stalled.close();
        // A half-open connection can stall the close handshake as well.
        connectionLost(stalled);
        return;
      }
      if (now - lastPong > 6500) {
        lastRtt = -1;
        currentLatencyText = "Chờ mạng…";
        syncStatText();
      }
      sendWs({ type: "ping", t: now, rttMs: lastRtt, displayFps: frameTimes.filter(t => t > Date.now() - 1000).length });
    }
  }, 2000);

  setInterval(function () {
    var now = Date.now();
    while (frameTimes.length > 0 && frameTimes[0] < now - 1000) {
      frameTimes.shift();
    }
    var txt = frameTimes.length + " fps";
    if (txt !== currentFpsText) {
      currentFpsText = txt;
      syncStatText();
    }
  }, 600);

  var pcCtx = null;
  var decodingFrame = false;
  var pendingFullBytes = null;
  var pendingTiles = [];
  var frameGeneration = 0;
  var streamPaused = false;

  function waitForFrame(clear) {
    frameGeneration++;
    decodingFrame = false;
    pendingFullBytes = null;
    pendingTiles = [];
    els.frameWait.querySelector("span").textContent = streamPaused
      ? "Đã tạm dừng. Chọn “Tiếp tục chiếu” trên máy tính."
      : "Đang chờ hình mới";
    els.frameWait.hidden = false;
    els.remoteCursor.style.display = "none";
    hasCursorPos = false;
    if (clear) els.pcCanvas.width = els.pcCanvas.width;
  }

  function drawDecodedBitmap(bmp, dx, dy, dw, dh, fullW, fullH) {
    var c = els.pcCanvas;
    var targetW = fullW || bmp.width;
    var targetH = fullH || bmp.height;
    var dimChanged = (c.width !== targetW || c.height !== targetH);
    if (dimChanged) {
      c.width = targetW;
      c.height = targetH;
      pcCtx = null;
    }
    if (!pcCtx) {
      pcCtx = c.getContext("2d", { alpha: false }) || c.getContext("2d");
    }
    if (dw && dh) {
      pcCtx.drawImage(bmp, dx, dy, dw, dh);
    } else {
      pcCtx.drawImage(bmp, 0, 0);
      els.frameWait.hidden = true;
    }
    if (bmp.close) { try { bmp.close(); } catch (e) {} }
    if (dimChanged || !c.style.width) fitCanvasToWrap();
    recordFrameFps();
  }

  function decodeBlobAsync(blob, onReady) {
    if (typeof createImageBitmap === "function") {
      createImageBitmap(blob).then(onReady, function () { onReady(null); });
      return;
    }
    var url = URL.createObjectURL(blob);
    var img = new Image();
    img.onload = function () {
      URL.revokeObjectURL(url);
      onReady(img);
    };
    img.onerror = function () {
      URL.revokeObjectURL(url);
      onReady(null);
    };
    img.src = url;
  }

  function pumpDecodeQueue() {
    if (decodingFrame || (!pendingFullBytes && !pendingTiles.length)) return;
    var generation = frameGeneration;
    var tile = pendingFullBytes ? null : pendingTiles.shift();
    var blob = new Blob([tile ? tile.bytes : pendingFullBytes], { type: "image/jpeg" });
    pendingFullBytes = null;
    decodingFrame = true;
    decodeBlobAsync(blob, function (bmp) {
      if (generation !== frameGeneration) {
        if (bmp && bmp.close) bmp.close();
        return;
      }
      decodingFrame = false;
      if (!bmp) requestFreshFrame();
      else if (!tile) drawDecodedBitmap(bmp);
      else drawDecodedBitmap(bmp, tile.tx, tile.ty, tile.tw, tile.th, tile.fullW, tile.fullH);
      pumpDecodeQueue();
    });
  }

  function renderLaptopFrame(jpegBytes) {
    pendingTiles = [];
    pendingFullBytes = jpegBytes;
    pumpDecodeQueue();
  }

  var lastTileKeyframeReqAt = -Infinity;
  function requestFreshFrame() {
    var now = performance.now();
    if (now - lastTileKeyframeReqAt > 300) {
      lastTileKeyframeReqAt = now;
      sendWs({ type: "request_keyframe" });
    }
  }
  function renderLaptopTile(pkt) {
    if (!els.frameWait.hidden) return requestFreshFrame();
    var fullW = pkt[1] | (pkt[2] << 8);
    var fullH = pkt[3] | (pkt[4] << 8);
    var tx = pkt[5] | (pkt[6] << 8);
    var ty = pkt[7] | (pkt[8] << 8);
    var tw = pkt[9] | (pkt[10] << 8);
    var th = pkt[11] | (pkt[12] << 8);
    if (pendingTiles.length >= 4) {
      pendingTiles.shift();
      requestFreshFrame();
    }
    pendingTiles.push({ fullW: fullW, fullH: fullH, tx: tx, ty: ty, tw: tw, th: th, bytes: pkt.subarray(13) });
    pumpDecodeQueue();
  }

  function applyCanvasTransform() {
    var wrapW = els.screenWrap.clientWidth || 1;
    var wrapH = els.screenWrap.clientHeight || 1;
    var baseW = els.pcCanvas.offsetWidth || wrapW;
    var baseH = els.pcCanvas.offsetHeight || wrapH;
    var maxX = Math.max(0, (baseW * zoomScale - wrapW) / 2 + 20);
    var maxY = Math.max(0, (baseH * zoomScale - wrapH) / 2 + 20);
    if (zoomScale <= 1.02) {
      zoomScale = 1.0;
      panX = 0;
      panY = 0;
    } else {
      panX = Math.max(-maxX, Math.min(maxX, panX));
      panY = Math.max(-maxY, Math.min(maxY, panY));
    }
    els.pcCanvas.style.transform = "translate(" + Math.round(panX) + "px, " + Math.round(panY) + "px) scale(" + zoomScale.toFixed(2) + ")";
    els.btnZoomCycle.textContent = "🔍 " + (zoomScale === 1 ? "1x" : (zoomScale.toFixed(1) + "x"));
    els.btnZoomCycle.classList.toggle("active", zoomScale > 1.05);
    updateRemoteCursor();
  }

  function updateRemoteCursor() {
    if (!els.remoteCursor || !hasCursorPos || isReadOnly) return;
    var rect = els.pcCanvas.getBoundingClientRect();
    var wRect = els.screenWrap.getBoundingClientRect();
    if (!rect.width || !rect.height) return;
    var px = (rect.left - wRect.left) + cursorNormX * rect.width;
    var py = (rect.top - wRect.top) + cursorNormY * rect.height;
    els.remoteCursor.style.display = "block";
    els.remoteCursor.style.opacity = "0.95";
    els.remoteCursor.style.transform = "translate3d(" + Math.round(px - 3) + "px," + Math.round(py - 2) + "px,0)";
    clearTimeout(cursorFadeTimer);
    cursorFadeTimer = setTimeout(function () {
      if (els.remoteCursor) els.remoteCursor.style.opacity = "0.28";
    }, 2200);
  }

  (function setupScreenTouch() {
    var lastTap = 0;
    var pressTimer = null;
    var longPressed = false;
    var isDragging = false;
    var multiTouchGesture = false;
    var didScrollWheel = false;
    var startX = 0, startY = 0, prevX = 0, prevY = 0, movedDist = 0;
    var pinchStartDist = 0, pinchStartZoom = 1, twoFingerMidY = null, twoFingerMidX = null;
    var isPinching = false;
    var deltaAccX = 0, deltaAccY = 0, deltaRaf = 0;
    var wheelAccY = 0;

    function flushMouseDelta() {
      deltaRaf = 0;
      var sendDx = Math.trunc(deltaAccX);
      var sendDy = Math.trunc(deltaAccY);
      if (sendDx !== 0 || sendDy !== 0) {
        deltaAccX -= sendDx;
        deltaAccY -= sendDy;
        sendWs({ type: "mouse_delta", dx: sendDx, dy: sendDy });
      }
    }

    function sendWheelStep(rawDy) {
      wheelAccY += rawDy * 3.0;
      var wdy = Math.trunc(wheelAccY);
      if (Math.abs(wdy) >= 6) {
        wheelAccY -= wdy;
        didScrollWheel = true;
        sendWs({ type: "mouse_wheel", dy: wdy, dx: 0 });
      }
    }

    function normCoords(clientX, clientY) {
      var rect = els.pcCanvas.getBoundingClientRect();
      if (!rect.width || !rect.height) return null;
      var x = (clientX - rect.left) / rect.width;
      var y = (clientY - rect.top) / rect.height;
      return {
        x: Math.max(0, Math.min(1, x)),
        y: Math.max(0, Math.min(1, y))
      };
    }

    function showRipple(clientX, clientY) {
      var wRect = els.screenWrap.getBoundingClientRect();
      els.touchRipple.style.left = (clientX - wRect.left) + "px";
      els.touchRipple.style.top = (clientY - wRect.top) + "px";
      els.touchRipple.classList.add("show");
      setTimeout(function () { els.touchRipple.classList.remove("show"); }, 260);
    }

    function releaseDragIfHeld() {
      if (isDragging) {
        isDragging = false;
        sendWs({ type: "mouse_btn", button: "left", action: "up" });
      }
    }

    els.pcCanvas.addEventListener("touchstart", function (e) {
      e.preventDefault();
      if (e.touches.length >= 2) {
        clearTimeout(pressTimer);
        releaseDragIfHeld();
        multiTouchGesture = true;
        isPinching = false;
        wheelAccY = 0;
        pinchStartDist = Math.hypot(
          e.touches[0].clientX - e.touches[1].clientX,
          e.touches[0].clientY - e.touches[1].clientY
        );
        pinchStartZoom = zoomScale;
        twoFingerMidX = (e.touches[0].clientX + e.touches[1].clientX) / 2;
        twoFingerMidY = (e.touches[0].clientY + e.touches[1].clientY) / 2;
        return;
      }
      if (e.touches.length !== 1) return;
      multiTouchGesture = false;
      didScrollWheel = false;
      var t = e.touches[0];
      startX = prevX = t.clientX;
      startY = prevY = t.clientY;
      movedDist = 0;
      wheelAccY = 0;
      longPressed = false;

      if (onScreenTrackpad || scrollMode) return;

      var pos = normCoords(t.clientX, t.clientY);
      if (!pos) return;

      if (dragMode) {
        isDragging = true;
        sendWs({ type: "mouse_move", x: pos.x, y: pos.y });
        sendWs({ type: "mouse_btn", button: "left", action: "down" });
        return;
      }

      pressTimer = setTimeout(function () {
        if (movedDist < 10) {
          longPressed = true;
          sendWs({ type: "mouse_move", x: pos.x, y: pos.y });
          sendWs({ type: "mouse_btn", button: "right", action: "click" });
          showRipple(t.clientX, t.clientY);
          if (navigator.vibrate) navigator.vibrate(30);
        }
      }, 430);
    }, { passive: false });

    els.pcCanvas.addEventListener("touchmove", function (e) {
      e.preventDefault();
      if (e.touches.length === 2) {
        var curDist = Math.hypot(
          e.touches[0].clientX - e.touches[1].clientX,
          e.touches[0].clientY - e.touches[1].clientY
        );
        var midX = (e.touches[0].clientX + e.touches[1].clientX) / 2;
        var midY = (e.touches[0].clientY + e.touches[1].clientY) / 2;
        if (!isPinching && pinchStartDist > 10 && Math.abs(curDist - pinchStartDist) > 34) {
          isPinching = true;
        }
        if (isPinching) {
          zoomScale = Math.max(1.0, Math.min(4.0, pinchStartZoom * (curDist / pinchStartDist)));
          if (twoFingerMidX !== null) {
            panX += (midX - twoFingerMidX);
            panY += (midY - twoFingerMidY);
          }
          applyCanvasTransform();
        } else if (twoFingerMidY !== null) {
          var dy2 = midY - twoFingerMidY;
          if (zoomScale > 1.05 && Math.abs(midX - twoFingerMidX) > Math.abs(dy2) * 1.4) {
            panX += (midX - twoFingerMidX);
            panY += dy2;
            applyCanvasTransform();
          } else {
            sendWheelStep(dy2);
          }
        }
        twoFingerMidX = midX;
        twoFingerMidY = midY;
        return;
      }

      if (e.touches.length !== 1) return;
      var t = e.touches[0];
      var dx = t.clientX - prevX;
      var dy = t.clientY - prevY;
      movedDist += Math.hypot(dx, dy);
      prevX = t.clientX;
      prevY = t.clientY;
      if (movedDist > 8) clearTimeout(pressTimer);

      if (scrollMode) {
        sendWheelStep(dy * 1.25);
        return;
      }

      if (onScreenTrackpad) {
        var mult = 2.25;
        deltaAccX += dx * mult;
        deltaAccY += dy * mult;
        if (els.pcCanvas.width > 0) {
          cursorNormX = Math.max(0, Math.min(1, cursorNormX + (dx * mult) / els.pcCanvas.width));
          cursorNormY = Math.max(0, Math.min(1, cursorNormY + (dy * mult) / els.pcCanvas.height));
          hasCursorPos = true;
          updateRemoteCursor();
        }
        if (!deltaRaf) {
          deltaRaf = (window.requestAnimationFrame || function (fn) { return setTimeout(fn, 14); })(flushMouseDelta);
        }
        return;
      }

      if (isDragging) {
        var pos = normCoords(t.clientX, t.clientY);
        if (pos) sendWs({ type: "mouse_move", x: pos.x, y: pos.y });
        return;
      }

      if (zoomScale > 1.05 && movedDist > 8) {
        panX += dx;
        panY += dy;
        applyCanvasTransform();
      }
    }, { passive: false });

    els.pcCanvas.addEventListener("touchend", function (e) {
      e.preventDefault();
      clearTimeout(pressTimer);
      twoFingerMidY = null;
      twoFingerMidX = null;
      isPinching = false;
      if (deltaRaf) {
        flushMouseDelta();
      }
      if (e.touches.length > 0) {
        if (e.touches.length === 1) {
          prevX = e.touches[0].clientX;
          prevY = e.touches[0].clientY;
        }
        return;
      }

      var wasMulti = multiTouchGesture;
      var wasWheel = didScrollWheel;
      multiTouchGesture = false;
      didScrollWheel = false;
      if (isDragging) {
        releaseDragIfHeld();
        return;
      }
      if (wasMulti || wasWheel || longPressed || e.changedTouches.length === 0) return;
      if (movedDist >= 12) return; // Was pan or trackpad/scroll slide

      var ct = e.changedTouches[0];
      showRipple(ct.clientX, ct.clientY);
      if (!onScreenTrackpad) {
        var pos = normCoords(ct.clientX, ct.clientY);
        if (pos) sendWs({ type: "mouse_move", x: pos.x, y: pos.y });
      }
      var now = Date.now();
      sendWs({ type: "mouse_btn", button: "left", action: "click" });
      lastTap = (now - lastTap < 270) ? 0 : now;
    }, { passive: false });

    cancelScreenTouch = function (e) {
      if (e) e.preventDefault();
      clearTimeout(pressTimer);
      releaseDragIfHeld();
      if (deltaRaf) {
        flushMouseDelta();
      }
      twoFingerMidY = null;
      twoFingerMidX = null;
      isPinching = false;
      if (e && e.touches && e.touches.length === 1) {
        prevX = e.touches[0].clientX;
        prevY = e.touches[0].clientY;
      }
      if (!e || !e.touches || e.touches.length === 0) {
        multiTouchGesture = false;
        didScrollWheel = false;
      }
    };
    els.pcCanvas.addEventListener("touchcancel", cancelScreenTouch, { passive: false });

    if (els.edgeScrollStrip) {
      var stripLastY = null;
      var stripAcc = 0;
      els.edgeScrollStrip.addEventListener("touchstart", function (e) {
        e.preventDefault();
        e.stopPropagation();
        if (e.touches.length > 0) stripLastY = e.touches[0].clientY;
        stripAcc = 0;
        els.edgeScrollStrip.classList.add("active");
      }, { passive: false });
      els.edgeScrollStrip.addEventListener("touchmove", function (e) {
        e.preventDefault();
        e.stopPropagation();
        if (e.touches.length === 0 || stripLastY === null) return;
        var y = e.touches[0].clientY;
        var dy = y - stripLastY;
        stripLastY = y;
        stripAcc += dy * 3.6;
        var step = Math.trunc(stripAcc);
        if (Math.abs(step) >= 6) {
          stripAcc -= step;
          sendWs({ type: "mouse_wheel", dy: step, dx: 0 });
        }
      }, { passive: false });
      els.edgeScrollStrip.addEventListener("touchend", function (e) {
        e.preventDefault();
        e.stopPropagation();
        stripLastY = null;
        els.edgeScrollStrip.classList.remove("active");
      }, { passive: false });
    }
  })();

  (function setupTrackpad() {
    var lastX = null;
    var lastY = null;
    var moved = false;
    var fingerCount = 0;
    var peakFingers = 0;
    var twoY = null;

    els.trackpadSurface.addEventListener("touchstart", function (e) {
      e.preventDefault();
      var startingNewGesture = (fingerCount === 0);
      fingerCount = e.touches.length;
      if (startingNewGesture) {
        moved = false;
        peakFingers = fingerCount;
      } else if (fingerCount > peakFingers) {
        peakFingers = fingerCount;
      }
      if (fingerCount === 1) {
        lastX = e.touches[0].clientX;
        lastY = e.touches[0].clientY;
        twoY = null;
      } else if (fingerCount === 2) {
        twoY = (e.touches[0].clientY + e.touches[1].clientY) / 2;
        lastX = null;
        lastY = null;
      } else {
        lastX = null;
        lastY = null;
        twoY = null;
      }
    }, { passive: false });

    els.trackpadSurface.addEventListener("touchmove", function (e) {
      e.preventDefault();
      var sens = Number(els.tpSensitivity.value) || 2.2;
      if (e.touches.length === 1 && lastX !== null) {
        var dx = Math.round((e.touches[0].clientX - lastX) * sens);
        var dy = Math.round((e.touches[0].clientY - lastY) * sens);
        if (Math.abs(dx) > 0 || Math.abs(dy) > 0) {
          moved = true;
          sendWs({ type: "mouse_delta", dx: dx, dy: dy });
          lastX = e.touches[0].clientX;
          lastY = e.touches[0].clientY;
        }
      } else if (e.touches.length === 2 && twoY !== null) {
        var avg = (e.touches[0].clientY + e.touches[1].clientY) / 2;
        var sdy = Math.round((avg - twoY) * 2.8);
        if (Math.abs(sdy) > 4) {
          moved = true;
          sendWs({ type: "mouse_wheel", dy: sdy, dx: 0 });
          twoY = avg;
        }
      }
    }, { passive: false });

    els.trackpadSurface.addEventListener("touchend", function (e) {
      e.preventDefault();
      if (!moved && e.touches.length === 0) {
        if (peakFingers === 2) sendWs({ type: "mouse_btn", button: "right", action: "click" });
        else if (peakFingers === 1) sendWs({ type: "mouse_btn", button: "left", action: "click" });
      }
      if (e.touches.length === 0) {
        lastX = null; lastY = null; twoY = null; fingerCount = 0; peakFingers = 0; moved = false;
      } else if (e.touches.length === 1) {
        lastX = e.touches[0].clientX;
        lastY = e.touches[0].clientY;
        twoY = null;
        fingerCount = 1;
      } else if (e.touches.length === 2) {
        twoY = (e.touches[0].clientY + e.touches[1].clientY) / 2;
        lastX = null;
        lastY = null;
        fingerCount = 2;
      }
    }, { passive: false });

    els.trackpadSurface.addEventListener("touchcancel", function () {
      lastX = null; lastY = null; twoY = null; fingerCount = 0; peakFingers = 0; moved = false;
    });
  })();

  var cameraPermission;
  function checkCastSupport(error) {
    var media = window.isSecureContext && navigator.mediaDevices;
    var denied = cameraPermission?.state === "denied";
    els.btnCastScreen.disabled = !media || !media.getDisplayMedia;
    els.btnCastCamFront.disabled = els.btnCastCamBack.disabled = !media || !media.getUserMedia || denied;
    var message = "";
    if (!window.isSecureContext) message = "Camera và chia sẻ màn hình cần HTTPS. Bật HTTPS LAN trên máy tính rồi quét lại mã QR.";
    else if (denied) message = "Quyền camera đang bị chặn. Hãy cho phép dùng camera trong cài đặt trang web rồi thử lại.";
    else if (error?.name === "NotAllowedError") message = "Chưa được cấp quyền. Hãy cho phép truy cập trong cài đặt trang web rồi thử lại.";
    else if (error?.name === "NotFoundError") message = "Không tìm thấy camera. Kiểm tra thiết bị hoặc thử camera khác.";
    else if (error) message = "Không mở được luồng. " + error.message;
    else if (els.btnCastCamFront.disabled) message = "Trình duyệt không hỗ trợ camera. Hãy thử bằng trình duyệt khác.";
    else if (els.btnCastScreen.disabled) message = "Trình duyệt không hỗ trợ chia sẻ màn hình. Bạn vẫn có thể dùng camera.";
    els.httpsWarnBox.textContent = message;
    els.httpsWarnBox.hidden = !message;
  }

  function checkCameraPermission() {
    checkCastSupport();
    if (!cameraPermission && !els.btnCastCamBack.disabled && navigator.permissions?.query) {
      navigator.permissions.query({ name: "camera" }).then(function (permission) {
        cameraPermission = permission;
        permission.onchange = function () { checkCastSupport(); };
        checkCastSupport();
      }).catch(function () {}); // Some browsers only report permission when capture starts.
    }
  }

  function startCast(mode) {
    if (!ws || ws.readyState !== 1 || isReadOnly || authRejected || manualDisconnected) {
      return toast("Cần kết nối có quyền điều khiển để truyền hình.");
    }
    stopCast();
    var mySeq = ++castSessionSeq;
    checkCastSupport();
    if (mode === "screen" ? els.btnCastScreen.disabled : els.btnCastCamFront.disabled) return;

    var promise = mode === "screen"
      ? navigator.mediaDevices.getDisplayMedia({ video: { frameRate: 24 }, audio: false })
      : navigator.mediaDevices.getUserMedia({ video: { facingMode: mode === "front" ? "user" : "environment", width: { ideal: 1280 }, height: { ideal: 720 } }, audio: false });

    promise.then(function (stream) {
      if (mySeq !== castSessionSeq || !ws || ws.readyState !== 1 || isReadOnly) {
        if (stream && stream.getTracks) stream.getTracks().forEach(function (t) { t.stop(); });
        return;
      }
      castStream = stream;
      els.castVideo.srcObject = stream;
      els.btnCastStop.style.display = "inline-block";
      els.castStatusText.textContent = "Đang kết nối…";
      if (!sendAction({ type: "phone_mirror_meta", active: true, source: mode })) return stopCast();

      var c = els.castCanvas;
      var ctx = c.getContext("2d");
      function canSendFrame() {
        return mySeq === castSessionSeq && castStream && ws && ws.readyState === 1 && (ws.bufferedAmount || 0) <= 1024 * 1024;
      }
      castTimer = setInterval(function () {
        if (!canSendFrame() || !els.castVideo.videoWidth) return;
        var vw = els.castVideo.videoWidth;
        var vh = els.castVideo.videoHeight;
        var maxW = 960;
        var w = vw > maxW ? maxW : vw;
        var h = Math.round(vh * (w / vw));
        if (c.width !== w || c.height !== h) { c.width = w; c.height = h; }
        ctx.drawImage(els.castVideo, 0, 0, w, h);
        c.toBlob(function (blob) {
          if (!blob || !canSendFrame()) return;
          blob.arrayBuffer().then(function (arrBuf) {
            if (!canSendFrame()) return;
            var jpg = new Uint8Array(arrBuf);
            var pkt = new Uint8Array(9 + jpg.length);
            pkt[0] = 0x02;
            pkt[1] = w & 0xff; pkt[2] = (w >> 8) & 0xff;
            pkt[3] = h & 0xff; pkt[4] = (h >> 8) & 0xff;
            pkt.set(jpg, 9);
            ws.send(pkt);
            els.castStatusText.textContent = "Đang chiếu lên máy tính";
          }).catch(function () { if (mySeq === castSessionSeq) stopCast(); });
        }, "image/jpeg", 0.65);
      }, 66);

      var tracks = stream.getVideoTracks();
      if (tracks && tracks.length > 0) {
        tracks[0].onended = function () {
          if (mySeq === castSessionSeq) stopCast();
        };
      }
    }).catch(function (err) {
      if (mySeq === castSessionSeq) {
        stopCast();
        checkCastSupport(err);
      }
    });
  }

  function stopCast() {
    castSessionSeq++;
    if (castTimer) { clearInterval(castTimer); castTimer = null; }
    if (castStream) {
      sendWs({ type: "phone_mirror_meta", active: false });
      castStream.getTracks().forEach(function (t) { t.stop(); });
      castStream = null;
    }
    els.castVideo.srcObject = null;
    els.btnCastStop.style.display = "none";
    els.castStatusText.textContent = "Đã dừng chiếu.";
  }

  function refreshSharedFiles() {
    if (isReadOnly) return;
    var socket = ws;
    fetch("/api/files?pin=" + encodeURIComponent(pin))
      .then(async function (r) {
        var data = await r.json();
        if (socket !== ws || isReadOnly) return;
        if (!r.ok || data.ok === false || !Array.isArray(data.shared)) throw new Error(data.error || "HTTP " + r.status);
        var list = data.shared;
        if (!list.length) {
          els.mobileSharedList.innerHTML = '<div class="upload-status">Chưa có tệp chia sẻ.</div>';
          return;
        }
        els.mobileSharedList.innerHTML = "";
        list.forEach(function (f) {
          var row = document.createElement("div");
          row.className = "m-file-row";
          row.innerHTML = "<span></span><a class='m-btn m-btn-glass'>Tải về</a>";
          row.querySelector("span").textContent = f.Name;
          row.querySelector("a").href = "/api/files/download?bucket=shared&name=" + encodeURIComponent(f.Name) + "&pin=" + encodeURIComponent(pin);
          els.mobileSharedList.appendChild(row);
        });
      }).catch(function (err) {
        if (socket === ws && !isReadOnly) els.mobileSharedList.textContent = "Không tải được danh sách file. " + err.message;
      });
  }

  var screenWakeLock = null;
  function updateScreenWakeLock() {
    var shouldHold = !manualDisconnected && (activeMode === "screen" || activeMode === "cast" || (activeMode === "tablet" && !document.getElementById("presentTools").hidden));
    if (!shouldHold) {
      if (screenWakeLock && screenWakeLock.release) {
        try { screenWakeLock.release().catch(function () {}); } catch (e) {}
      }
      screenWakeLock = null;
      return;
    }
    if (!screenWakeLock && navigator.wakeLock && navigator.wakeLock.request && document.visibilityState === "visible") {
      try {
        navigator.wakeLock.request("screen").then(function (lk) {
          screenWakeLock = lk;
          lk.addEventListener("release", function () { screenWakeLock = null; });
        }).catch(function () {});
      } catch (e) {}
    }
  }
  document.addEventListener("visibilitychange", function () {
    if (document.visibilityState === "visible") {
      lastPong = performance.now();
      updateScreenWakeLock();
    }
    else releaseControls();
  });
  window.addEventListener("pagehide", endSessionMedia);
  window.addEventListener("blur", releaseControls);

  function disconnectSession(reason) {
    session++;
    clearTimeout(reconnectTimer);
    endSessionMedia();
    manualDisconnected = true;
    els.shell.inert = true;
    clearPrivateData();
    waitForFrame(true);
    if (immersiveFs) setImmersiveFullscreen(false);
    els.mSessionCode.textContent = els.mVersion.textContent = "";
    if (activeMode !== "screen") document.querySelector('[data-mode="screen"]').click();
    updateScreenWakeLock();
    els.mWsDot.classList.add("off");
    if (els.fsWsDot) els.fsWsDot.classList.add("off");
    els.mStatusText.textContent = "Đã ngắt kết nối";
    if (ws) { try { ws.close(); } catch (e) {} ws = null; }
    try { localStorage.removeItem("nexlink_pin"); } catch (e) {}
    pin = "";
    els.pinInput.value = "";
    els.pinPromptText.textContent = reason || "Đã ngắt kết nối. Nhập PIN hoặc quét lại QR.";
    els.pinOverlay.style.display = "grid";
  }

  els.btnMobileDisconnect.onclick = function () {
    disconnectSession("Đã ngắt kết nối. Nhập PIN hoặc quét lại QR.");
  };

  document.getElementById("pinForm").onsubmit = function (event) {
    event.preventDefault();
    var value = els.pinInput.value.trim();
    if (!/^\d{4,8}$/.test(value)) {
      els.pinPromptText.textContent = "Hãy nhập từ 4 đến 8 chữ số.";
      return;
    }
    verifyPinAndConnect(value);
  };

  function toggleMore(open) {
    els.btnMoreModes.setAttribute("aria-expanded", String(open));
    els.moreModes.hidden = !open;
  }
  els.btnMoreModes.onclick = function () { toggleMore(els.moreModes.hidden); };

  var dockDialog = document.getElementById("dockDialog");
  (function setupDock() {
    var buttons = Array.from(els.bottomDock.querySelectorAll("[data-mode]"));
    var defaults = buttons.map(b => b.dataset.mode);
    var order = defaults.slice();
    var edit = document.getElementById("editDock");
    var slots = defaults.slice(0, 4).map(function (_, index) {
      var label = document.createElement("label");
      label.textContent = String(index + 1);
      var select = document.createElement("select");
      buttons.forEach(b => select.add(new Option(b.textContent.trim(), b.dataset.mode)));
      label.appendChild(select);
      document.getElementById("dockSlots").appendChild(label);
      select.onchange = function () {
        var other = draft.indexOf(select.value);
        draft[other] = draft[index];
        draft[index] = select.value;
        showDraft();
      };
      return select;
    });
    var draft;
    function showDraft() { slots.forEach((slot, i) => slot.value = draft[i]); }
    function placeButtons() {
      order.forEach(function (mode, index) {
        var button = buttons[defaults.indexOf(mode)];
        if (index < slots.length) els.bottomDock.insertBefore(button, els.btnMoreModes);
        else els.moreModes.insertBefore(button, edit);
      });
      els.btnMoreModes.classList.toggle("active", order.indexOf(activeMode) >= slots.length);
    }
    try {
      var saved = JSON.parse(localStorage.getItem("nexlink_dock"));
      if (Array.isArray(saved) && saved.length === defaults.length && defaults.every(mode => saved.includes(mode))) {
        order = saved;
        placeButtons();
      }
    } catch (e) {}
    edit.onclick = function () {
      toggleMore(false);
      els.btnMoreModes.focus();
      draft = order.slice();
      showDraft();
      dockDialog.showModal();
    };
    document.getElementById("cancelDock").onclick = () => dockDialog.close();
    document.getElementById("resetDock").onclick = function () { draft = defaults.slice(); showDraft(); };
    document.getElementById("saveDock").onclick = function () {
      order = draft;
      placeButtons();
      dockDialog.close();
      try { localStorage.setItem("nexlink_dock", JSON.stringify(order)); }
      catch (e) { toast("Trình duyệt chặn lưu. Bố cục chỉ áp dụng cho lần mở này."); }
    };
  })();

  document.addEventListener("click", function (event) {
    if (!els.bottomDock.contains(event.target)) toggleMore(false);
  });
  document.addEventListener("keydown", function (event) {
    if (event.key === "Escape" && !els.moreModes.hidden) {
      toggleMore(false);
      els.btnMoreModes.focus();
    }
  });
  document.querySelectorAll("[data-mode]").forEach(function (btn) {
    btn.onclick = function () {
      var nextMode = btn.getAttribute("data-mode");
      if (isReadOnly && nextMode !== "screen") return;
      if (nextMode !== activeMode) {
        releaseControls();
        if (nextMode === "screen") waitForFrame(true);
      }
      activeMode = nextMode;
      var extra = els.moreModes.contains(btn);
      if (extra) els.btnMoreModes.focus();
      toggleMore(false);
      els.btnMoreModes.classList.toggle("active", extra);
      document.querySelectorAll("[data-mode]").forEach(function (b) {
        b.classList.remove("active");
        b.removeAttribute("aria-current");
      });
      document.querySelectorAll(".mode-view").forEach(function (v) { v.classList.remove("active"); });
      btn.classList.add("active");
      btn.setAttribute("aria-current", "true");
      document.getElementById("view-" + activeMode).classList.add("active");
      sendWs({ type: "stream_pref", wantsStream: activeMode === "screen" });
      updateScreenWakeLock();
      if (activeMode === "cast") checkCameraPermission();
      if (activeMode === "files") refreshSharedFiles();
    };
  });

  function setImmersiveFullscreen(enable) {
    immersiveFs = !!enable;
    hudCollapsed = immersiveFs;
    document.body.classList.toggle("immersive-fs", immersiveFs);
    if (els.fsHudBar) els.fsHudBar.style.display = immersiveFs ? "flex" : "none";
    els.btnHudExpand.style.display = "none";
    els.btnMobileFullscreen.classList.toggle("active", immersiveFs);

    if (immersiveFs) {
      try {
        if (!document.fullscreenElement && document.documentElement.requestFullscreen) {
          var p = document.documentElement.requestFullscreen();
          if (p && p.catch) p.catch(function () {});
        }
      } catch (e) {}
      try {
        if (screen.orientation && screen.orientation.lock) {
          var lp = screen.orientation.lock("landscape");
          if (lp && lp.catch) lp.catch(function () {});
        }
      } catch (e) {}
    } else {
      try {
        if (document.fullscreenElement && document.exitFullscreen) {
          var ep = document.exitFullscreen();
          if (ep && ep.catch) ep.catch(function () {});
        }
      } catch (e) {}
      try {
        if (screen.orientation && screen.orientation.unlock) {
          screen.orientation.unlock();
        }
      } catch (e) {}
    }

    setTimeout(fitCanvasToWrap, 80);
    setTimeout(fitCanvasToWrap, 280);
  }

  els.btnHudCollapse.onclick = function () {
    setImmersiveFullscreen(true);
  };
  els.btnHudExpand.onclick = function () {
    if (immersiveFs) {
      els.btnHudExpand.style.display = "none";
      if (els.fsHudBar) els.fsHudBar.style.display = "flex";
    } else {
      setImmersiveFullscreen(false);
    }
  };
  if (els.fsHideBarBtn) {
    els.fsHideBarBtn.onclick = function () {
      if (els.fsHudBar) els.fsHudBar.style.display = "none";
      els.btnHudExpand.style.display = "block";
    };
  }
  if (els.fsExitBtn) {
    els.fsExitBtn.onclick = function () { setImmersiveFullscreen(false); };
  }
  if (els.fsTrackpadBtn) {
    els.fsTrackpadBtn.onclick = function () {
      els.btnOnScreenTrackpad.onclick();
    };
  }
  if (els.fsScrollBtn) {
    els.fsScrollBtn.onclick = function () {
      if (els.btnScrollMode) els.btnScrollMode.onclick();
    };
  }
  if (els.fsKbdBtn) {
    els.fsKbdBtn.onclick = function () { els.btnToggleKeyboard.onclick(); };
  }
  if (els.fsZoomBtn) {
    els.fsZoomBtn.onclick = function () { els.btnZoomCycle.onclick(); };
  }
  document.addEventListener("fullscreenchange", function () {
    if (!document.fullscreenElement && immersiveFs) {
      setImmersiveFullscreen(false);
    } else {
      setTimeout(fitCanvasToWrap, 100);
    }
  });
  window.addEventListener("resize", function () {
    setTimeout(fitCanvasToWrap, 60);
    applyCanvasTransform();
  });
  window.addEventListener("orientationchange", function () {
    setTimeout(fitCanvasToWrap, 120);
    setTimeout(fitCanvasToWrap, 360);
  });

  els.btnToggleKeyboard.onclick = function () {
    els.kbdDrawer.style.display = els.kbdDrawer.style.display === "none" ? "flex" : "none";
    setTimeout(fitCanvasToWrap, 60);
  };
  els.btnDragMode.onclick = function () {
    dragMode = !dragMode;
    els.btnDragMode.classList.toggle("active", dragMode);
    els.btnDragMode.textContent = dragMode ? "✋ Kéo thả: BẬT" : "✋ Kéo thả: Tắt";
  };
  els.btnRightClickQuick.onclick = function () { sendWs({ type: "mouse_btn", button: "right", action: "click" }); };
  els.btnSwitchMonitor.onclick = function () {
    sendAction({ type: "stream_pref", monitorIndex: (currentMonitor + 1) % Math.max(1, monitorCount) });
  };
  els.btnMobileFullscreen.onclick = function () {
    setImmersiveFullscreen(!immersiveFs);
  };
  els.btnZoomCycle.onclick = function () {
    if (zoomScale < 1.5) zoomScale = 2.0;
    else if (zoomScale < 2.6) zoomScale = 3.0;
    else {
      zoomScale = 1.0;
      if (followCursor) {
        followCursor = false;
        els.btnFollowCursor.classList.remove("active");
      }
    }
    applyCanvasTransform();
  };
  els.btnFollowCursor.onclick = function () {
    followCursor = !followCursor;
    els.btnFollowCursor.classList.toggle("active", followCursor);
    if (followCursor && zoomScale < 1.5) {
      zoomScale = 2.2;
      applyCanvasTransform();
    } else if (!followCursor) {
      zoomScale = 1.0;
      applyCanvasTransform();
    }
    toast(followCursor ? "🎯 Tự phóng to & bám theo chuột Laptop!" : "Đã tắt bám theo chuột");
  };
  els.btnFocusWindow.onclick = function () {
    sendAction({ type: "stream_pref", focusWindow: !focusWindow });
  };
  els.btnOnScreenTrackpad.onclick = function () {
    onScreenTrackpad = !onScreenTrackpad;
    if (onScreenTrackpad && scrollMode) {
      scrollMode = false;
      if (els.btnScrollMode) els.btnScrollMode.classList.remove("active");
      if (els.fsScrollBtn) els.fsScrollBtn.classList.remove("active");
    }
    els.btnOnScreenTrackpad.classList.toggle("active", onScreenTrackpad);
    if (els.fsTrackpadBtn) els.fsTrackpadBtn.classList.toggle("active", onScreenTrackpad);
    toast(onScreenTrackpad ? "🖱️ Vuốt để rê chuột PC mượt 60Hz, vuốt thanh ⇅ mép phải để cuộn!" : "👆 Chế độ chạm trực tiếp");
  };
  if (els.btnScrollMode) {
    els.btnScrollMode.onclick = function () {
      scrollMode = !scrollMode;
      if (scrollMode && onScreenTrackpad) {
        onScreenTrackpad = false;
        els.btnOnScreenTrackpad.classList.remove("active");
        if (els.fsTrackpadBtn) els.fsTrackpadBtn.classList.remove("active");
      }
      els.btnScrollMode.classList.toggle("active", scrollMode);
      if (els.fsScrollBtn) els.fsScrollBtn.classList.toggle("active", scrollMode);
      toast(scrollMode ? "🎡 Đang bật Lăn chuột 1 ngón — vuốt lên/xuống để cuộn, chạm để click!" : "Đã tắt chế độ Lăn chuột 1 ngón");
    };
  }

  function sendText(input) {
    var value = input.value;
    if (!value) return;
    sendCommand({ type: "key_text", text: value }, function () {
      if (input.value === value) input.value = "";
    });
  }
  els.btnSendText.onclick = function () { sendText(els.remoteTextInput); };
  els.btnTpSendText.onclick = function () { sendText(els.tpTextInput); };
  els.btnTpLeft.onclick = function () { sendWs({ type: "mouse_btn", button: "left", action: "click" }); };
  els.btnTpRight.onclick = function () { sendWs({ type: "mouse_btn", button: "right", action: "click" }); };

  document.querySelectorAll("[data-combo]").forEach(function (b) {
      b.onclick = function () {
        if (activeMode === "tablet") endDrawing();
        sendAction({ type: "key_combo", combo: b.getAttribute("data-combo") });
      };
  });

  function setStudioModeUi(mode) {
    if (!els.studioModeBtns) return;
    Array.prototype.forEach.call(els.studioModeBtns, function (b) {
      b.classList.toggle("active", b.getAttribute("data-studio-mode") === mode);
    });
  }
  if (els.studioModeBtns) {
    Array.prototype.forEach.call(els.studioModeBtns, function (btn) {
      btn.onclick = function () {
        var mode = btn.getAttribute("data-studio-mode") || "both";
        sendAction({ type: "studio_mode", mode: mode });
      };
    });
  }
  function renderReplay(replay) {
    var available = replay && replay.enabled && !replay.privacyPaused && replay.bufferedFrames > 0;
    var label = !replay ? "Đang kiểm tra" : replay.privacyPaused ? "Riêng tư" :
      !replay.enabled ? "Đã tắt" : !available ? "Đang tích lũy" :
      "Có thể lưu " + (replay.bufferedSeconds > 0 ? replay.bufferedSeconds + " giây" : "dưới 1 giây");
    els.mReplayStatus.textContent = "Replay · " + label;
    els.btnMobileReplay30s.disabled = !available || isReadOnly;
  }
  els.btnMobileReplay30s.onclick = function () {
    if (sendAction({ type: "save_replay" })) toast("Đang chờ máy tính lưu video…");
  };

  els.btnCastScreen.onclick = function () { startCast("screen"); };
  els.btnCastCamBack.onclick = function () { startCast("back"); };
  els.btnCastCamFront.onclick = function () { startCast("front"); };
  els.btnCastStop.onclick = stopCast;

  function makeMobileResumeKey(file) {
    var raw = "received|" + file.name + "|" + file.size + "|" + (file.lastModified || 0);
    var h = 2166136261;
    for (var i = 0; i < raw.length; i++) {
      h ^= raw.charCodeAt(i);
      h = Math.imul(h, 16777619);
    }
    return "nexlink_mup_" + (h >>> 0).toString(16);
  }

  function createSha256Hasher() {
    var K = [
      0x428a2f98, 0x71374491, 0xb5c0fbcf, 0xe9b5dba5, 0x3956c25b, 0x59f111f1, 0x923f82a4, 0xab1c5ed5,
      0xd807aa98, 0x12835b01, 0x243185be, 0x550c7dc3, 0x72be5d74, 0x80deb1fe, 0x9bdc06a7, 0xc19bf174,
      0xe49b69c1, 0xefbe4786, 0x0fc19dc6, 0x240ca1cc, 0x2de92c6f, 0x4a7484aa, 0x5cb0a9dc, 0x76f988da,
      0x983e5152, 0xa831c66d, 0xb00327c8, 0xbf597fc7, 0xc6e00bf3, 0xd5a79147, 0x06ca6351, 0x14292967,
      0x27b70a85, 0x2e1b2138, 0x4d2c6dfc, 0x53380d13, 0x650a7354, 0x766a0abb, 0x81c2c92e, 0x92722c85,
      0xa2bfe8a1, 0xa81a664b, 0xc24b8b70, 0xc76c51a3, 0xd192e819, 0xd6990624, 0xf40e3585, 0x106aa070,
      0x19a4c116, 0x1e376c08, 0x2748774c, 0x34b0bcb5, 0x391c0cb3, 0x4ed8aa4a, 0x5b9cca4f, 0x682e6ff3,
      0x748f82ee, 0x78a5636f, 0x84c87814, 0x8cc70208, 0x90befffa, 0xa4506ceb, 0xbef9a3f7, 0xc67178f2
    ];
    var H = [0x6a09e667, 0xbb67ae85, 0x3c6ef372, 0xa54ff53a, 0x510e527f, 0x9b05688c, 0x1f83d9ab, 0x5be0cd19];
    var W = new Int32Array(64);
    var block = new Uint8Array(64);
    var bLen = 0;
    var totalBytes = 0;
    function rotr(x, n) { return (x >>> n) | (x << (32 - n)); }
    function compress(buf, off) {
      var i, t1, t2, s0, s1, ch, maj;
      for (i = 0; i < 16; i++) {
        var j = off + i * 4;
        W[i] = (buf[j] << 24) | (buf[j + 1] << 16) | (buf[j + 2] << 8) | buf[j + 3];
      }
      for (i = 16; i < 64; i++) {
        s0 = rotr(W[i - 15], 7) ^ rotr(W[i - 15], 18) ^ (W[i - 15] >>> 3);
        s1 = rotr(W[i - 2], 17) ^ rotr(W[i - 2], 19) ^ (W[i - 2] >>> 10);
        W[i] = (W[i - 16] + s0 + W[i - 7] + s1) | 0;
      }
      var a = H[0], b = H[1], c = H[2], d = H[3], e = H[4], f = H[5], g = H[6], h = H[7];
      for (i = 0; i < 64; i++) {
        s1 = rotr(e, 6) ^ rotr(e, 11) ^ rotr(e, 25);
        ch = (e & f) ^ ((~e) & g);
        t1 = (h + s1 + ch + K[i] + W[i]) | 0;
        s0 = rotr(a, 2) ^ rotr(a, 13) ^ rotr(a, 22);
        maj = (a & b) ^ (a & c) ^ (b & c);
        t2 = (s0 + maj) | 0;
        h = g; g = f; f = e; e = (d + t1) | 0;
        d = c; c = b; b = a; a = (t1 + t2) | 0;
      }
      H[0] = (H[0] + a) | 0; H[1] = (H[1] + b) | 0; H[2] = (H[2] + c) | 0; H[3] = (H[3] + d) | 0;
      H[4] = (H[4] + e) | 0; H[5] = (H[5] + f) | 0; H[6] = (H[6] + g) | 0; H[7] = (H[7] + h) | 0;
    }
    return {
      update: function (arr) {
        var pos = 0;
        totalBytes += arr.length;
        if (bLen > 0) {
          var need = Math.min(64 - bLen, arr.length);
          block.set(arr.subarray(0, need), bLen);
          bLen += need; pos += need;
          if (bLen === 64) { compress(block, 0); bLen = 0; }
        }
        while (pos + 64 <= arr.length) { compress(arr, pos); pos += 64; }
        if (pos < arr.length) {
          block.set(arr.subarray(pos), 0);
          bLen = arr.length - pos;
        }
      },
      hex: function () {
        var pad = new Uint8Array(bLen < 56 ? 64 : 128);
        pad.set(block.subarray(0, bLen), 0);
        pad[bLen] = 0x80;
        var hi = Math.floor((totalBytes * 8) / 4294967296);
        var lo = (totalBytes * 8) >>> 0;
        var p = pad.length - 8;
        pad[p] = (hi >>> 24) & 0xff; pad[p + 1] = (hi >>> 16) & 0xff; pad[p + 2] = (hi >>> 8) & 0xff; pad[p + 3] = hi & 0xff;
        pad[p + 4] = (lo >>> 24) & 0xff; pad[p + 5] = (lo >>> 16) & 0xff; pad[p + 6] = (lo >>> 8) & 0xff; pad[p + 7] = lo & 0xff;
        for (var i = 0; i < pad.length; i += 64) compress(pad, i);
        var out = "";
        for (i = 0; i < 8; i++) out += ("00000000" + (H[i] >>> 0).toString(16)).slice(-8);
        return out;
      }
    };
  }

  function readBlobBuffer(blob) {
    if (blob.arrayBuffer) return blob.arrayBuffer();
    return new Promise(function (resolve, reject) {
      var fr = new FileReader();
      fr.onload = function () { resolve(fr.result); };
      fr.onerror = reject;
      fr.readAsArrayBuffer(blob);
    });
  }

  function computeFileSha256Mobile(file) {
    if (window.crypto && window.crypto.subtle && file.size <= 64 * 1024 * 1024) {
      return readBlobBuffer(file).then(function (buf) {
        return window.crypto.subtle.digest("SHA-256", buf);
      }).then(function (hb) {
        var a = new Uint8Array(hb), s = "";
        for (var i = 0; i < a.length; i++) s += ("0" + a[i].toString(16)).slice(-2);
        return s;
      }).catch(function () { return computeStreamingSha256(file); });
    }
    return computeStreamingSha256(file);
  }

  function computeStreamingSha256(file) {
    var hasher = createSha256Hasher();
    var pos = 0;
    var STEP = 2097152; // 2 MB per slice
    function step() {
      if (pos >= file.size) return Promise.resolve(hasher.hex());
      var nextPos = Math.min(file.size, pos + STEP);
      var slice = file.slice(pos, nextPos);
      pos = nextPos;
      return readBlobBuffer(slice).then(function (buf) {
        hasher.update(new Uint8Array(buf));
        return step();
      });
    }
    return step();
  }

  function mobileUploadChunked(f, onProgress, signal) {
    var CHUNK = 1048576;
    var resumeKey = makeMobileResumeKey(f);
    var savedId = "";
    var savedTok = "";
    try {
      var stored = JSON.parse(localStorage.getItem(resumeKey) || "null");
      if (stored && stored.id) { savedId = stored.id; savedTok = stored.token || ""; }
    } catch (e) {}
    var id = savedId;
    var tok = savedTok;
    var total = f.size;
    var pq = "&pin=" + encodeURIComponent(pin);

    return fetch("/api/files/upload/init?pin=" + encodeURIComponent(pin), {
      signal: signal,
      method: "POST",
      headers: { "Content-Type": "application/json" },
      body: JSON.stringify({ bucket: "received", id: savedId, token: savedTok, name: f.name, totalSize: total })
    }).then(function (r) {
      return r.json().then(function (res) {
        if (!r.ok || !res.ok) throw new Error(res.error || ("HTTP " + r.status));
        id = res.id;
        tok = res.token || "";
        if (res.completed) {
          try { localStorage.removeItem(resumeKey); } catch (e) {}
          if (onProgress) onProgress(total, total);
          return { completed: true, name: res.name || f.name };
        }
        try { localStorage.setItem(resumeKey, JSON.stringify({ id: id, token: tok })); } catch (e) {}
        return { completed: false, offset: res.offset || 0 };
      });
    }).then(function (initInfo) {
      if (initInfo && initInfo.completed) {
        return { ok: true, name: initInfo.name, alreadyCompleted: true };
      }
      var offset = (initInfo && initInfo.offset) || 0;
      var retries = 0;
      var MAX_RETRIES = 3;
      function nextChunk() {
        if (signal.aborted) throw signal.reason;
        if (onProgress) onProgress(offset, total);
        if (offset >= total) return Promise.resolve();
        var curOffset = offset;
        var slice = f.slice(curOffset, Math.min(total, curOffset + CHUNK));
        return fetch("/api/files/upload/chunk?bucket=received&id=" + encodeURIComponent(id) + "&offset=" + curOffset + pq, {
          signal: signal,
          method: "POST",
          headers: { "X-Upload-Token": tok },
          body: slice
        }).then(function (r) {
          return r.text().then(function (txt) {
            var res;
            try { res = JSON.parse(txt); }
            catch (pe) { return { retryNet: true, err: pe }; }
            if (r.ok && res && res.ok) {
              retries = 0;
              offset = res.offset;
              return { retry: false };
            }
            if (res && typeof res.offset === "number" && res.offset !== curOffset && retries < MAX_RETRIES) {
              retries++;
              offset = res.offset;
              return { retry: true };
            }
            var e = new Error((res && res.error) || ("Chunk HTTP " + r.status));
            e.fatal = (r.status >= 400 && r.status < 500) || r.status === 507;
            throw e;
          });
        }).catch(function (err) {
          if (signal.aborted || (err && err.fatal)) throw err;
          return { retryNet: true, err: err };
        }).then(function (stepRes) {
          if (stepRes.retry) return nextChunk();
          if (stepRes.retryNet) {
            if (retries >= MAX_RETRIES) throw (stepRes.err || new Error("Mất kết nối khi gửi tệp"));
            retries++;
            return fetch("/api/files/upload/status?bucket=received&id=" + encodeURIComponent(id) + pq, {
              signal: signal,
              headers: { "X-Upload-Token": tok }
            })
              .then(function (sr) { return sr.json(); })
              .then(function (st) {
                if (st && st.exists && typeof st.offset === "number") {
                  if (st.offset > curOffset) retries = 0;
                  offset = st.offset;
                }
              }, function () {})
              .then(function () { return new Promise(function (resolve) { setTimeout(resolve, 1000); }); })
              .then(nextChunk);
          }
          return nextChunk();
        });
      }
      return nextChunk().then(function () {
        return computeFileSha256Mobile(f);
      }).then(function (sha256) {
        var compAttempt = 0;
        function sendComplete() {
          if (signal.aborted) throw signal.reason;
          return fetch("/api/files/upload/complete?pin=" + encodeURIComponent(pin), {
            signal: signal,
            method: "POST",
            headers: { "Content-Type": "application/json", "X-Upload-Token": tok },
            body: JSON.stringify({ bucket: "received", id: id, token: tok, sha256: sha256 })
          }).then(function (r) {
            return r.text().then(function (txt) {
              var res = JSON.parse(txt);
              if (!r.ok || !res.ok) {
                var fe = new Error((res && res.error) || ("Complete HTTP " + r.status));
                fe.fatal = (r.status >= 400 && r.status < 500);
                throw fe;
              }
              try { localStorage.removeItem(resumeKey); } catch (e) {}
              return res;
            });
          }).catch(function (err) {
            if (!signal.aborted && (!err || !err.fatal) && compAttempt < 2) {
              compAttempt++;
              return new Promise(function (resolve) { setTimeout(resolve, 1000); }).then(sendComplete);
            }
            throw err;
          });
        }
        return sendComplete();
      });
    });
  }

  var enqueue = window.TransferQueue.create(els.uploadStatus, mobileUploadChunked);
  els.mobileUploadInput.onchange = function () {
    if (!isReadOnly && !manualDisconnected) enqueue(this.files);
    this.value = "";
  };

  var syncedClip = "";
  function previewClip(show) {
    els.mobileClipPreview.hidden = !show;
    els.btnPreviewClip.textContent = show ? "Ẩn" : "Xem";
    els.btnPreviewClip.setAttribute("aria-expanded", String(show));
  }
  function replaceClip(text) {
    els.mobileClipText.value = text;
    syncedClip = els.mobileClipText.value;
    els.mobileClipPreview.textContent = "";
    els.mobileClipNotice.hidden = true;
    previewClip(false);
  }
  function syncClipboard(text) {
    if (isReadOnly || manualDisconnected) return;
    text = text.replace(/\r\n?/g, "\n");
    if (els.mobileClipText.value === syncedClip || els.mobileClipText.value === text) {
      replaceClip(text);
    } else {
      els.mobileClipPreview.textContent = text;
      els.mobileClipNotice.hidden = text === syncedClip;
    }
  }
  els.btnPreviewClip.onclick = function () { previewClip(els.mobileClipPreview.hidden); };
  document.getElementById("btnReplaceClip").onclick = function () {
    replaceClip(els.mobileClipPreview.textContent);
    els.mobileClipText.focus();
  };

  els.btnMobilePushClip.onclick = function () {
    sendCommand({ type: "clipboard_push", text: els.mobileClipText.value }, function () {
      toast("Đã gửi bộ nhớ tạm lên máy tính!");
    });
  };
  els.btnMobileCopyClip.onclick = function () {
    copyText(els.mobileClipText.value);
  };
  function copyText(txt) {
    if (!txt) return toast("Chưa có nội dung để sao chép.");
    if (!navigator.clipboard || typeof navigator.clipboard.writeText !== "function") {
      toast("Hãy chọn và sao chép văn bản thủ công.");
      return;
    }
    navigator.clipboard.writeText(txt).then(function () {
      toast("Đã sao chép.");
    }).catch(function () {
      toast("Không thể tự sao chép. Hãy sao chép thủ công.");
    });
  }

  function playPcAudioPacket(pkt) {
    if (!audioCtx) return;
    var sampleRate = pkt[1] | (pkt[2] << 8);
    var channels = pkt[3] || 2;
    var offset = 5;
    if (!sampleRate) {
      if (pkt.length < 9) return;
      sampleRate = new DataView(pkt.buffer, pkt.byteOffset).getUint32(5, true);
      offset = 9;
    }
    var pcmBytes = pkt.subarray(offset);
    var sampleCount = Math.floor(pcmBytes.length / 2);
    var frameCount = Math.floor(sampleCount / channels);
    if (frameCount <= 0 || sampleRate < 8000 || sampleRate > 192000 || channels > 32) return;

    var audioBuf = audioCtx.createBuffer(channels, frameCount, sampleRate);
    var dv = new DataView(pcmBytes.buffer, pcmBytes.byteOffset, pcmBytes.byteLength);
    for (var ch = 0; ch < channels; ch++) {
      var out = audioBuf.getChannelData(ch);
      for (var i = 0; i < frameCount; i++) {
        var s = dv.getInt16((i * channels + ch) * 2, true);
        out[i] = s / 32768.0;
      }
    }

    var now = audioCtx.currentTime;
    if (audioNextTime < now || audioNextTime - now > 0.25) {
      audioNextTime = now + 0.04;
    }
    var src = audioCtx.createBufferSource();
    src.buffer = audioBuf;
    src.connect(audioCtx.destination);
    src.start(audioNextTime);
    audioNextTime += audioBuf.duration;
  }

  function renderMobileDeck() {
    var targetProf = autoDeckMode ? activeAppProfile : manualDeckProfile;
    var items = deckButtons.filter(function (b) { return (b.Profile || "Default") === targetProf; });
    if (!items.length) {
      items = deckButtons.filter(function (b) { return (b.Profile || "Default") === "Default"; });
    }
    els.mDeckGrid.innerHTML = "";
    items.forEach(function (b) {
      var btn = document.createElement("button");
      btn.className = "deck-btn " + (b.Accent || "");
      btn.textContent = b.Icon || "⚡";
      var label = document.createElement("span");
      label.textContent = b.Label || "";
      btn.appendChild(label);
      btn.onclick = function () {
        if (sendAction({ type: "deck_exec", id: b.Id }) && navigator.vibrate) navigator.vibrate(15);
      };
      els.mDeckGrid.appendChild(btn);
    });
  }

  els.btnToggleAudio.onclick = function () {
    if (!sendAction({ type: "audio_pref", wantsAudio: !wantsAudio })) return;
    wantsAudio = !wantsAudio;
    if (wantsAudio) {
      var Ctx = window.AudioContext || window.webkitAudioContext;
      if (!audioCtx && Ctx) audioCtx = new Ctx();
      if (audioCtx && audioCtx.state === "suspended") audioCtx.resume();
      audioNextTime = 0;
    } else if (audioCtx && audioCtx.state === "running" && audioCtx.suspend) {
      audioNextTime = 0;
      try { audioCtx.suspend(); } catch (e) {}
    }
    els.btnToggleAudio.classList.toggle("active", wantsAudio);
    els.btnToggleAudio.textContent = wantsAudio ? "🔊 Loa PC: BẬT" : "🔊 Loa PC: Tắt";
  };

  document.querySelectorAll("[data-mprof]").forEach(function (pill) {
    pill.onclick = function () {
      document.querySelectorAll("[data-mprof]").forEach(function (p) { p.classList.remove("active"); });
      pill.classList.add("active");
      var v = pill.getAttribute("data-mprof");
      if (v === "AUTO") {
        autoDeckMode = true;
      } else {
        autoDeckMode = false;
        manualDeckProfile = v;
      }
      renderMobileDeck();
    };
  });

  (function setupTablet() {
    var canvas = els.tabletCanvas;
    var drawing = false;
    var laserMode = false;
    var dot = document.getElementById("laserDot");
    var holdTimer;
    var laserStarted;
    var lastPt = null;

    function pointLaser(hold) {
      if (!drawing || !laserMode) return;
      if (!sendAction({ type: "laser_move", x: lastPt.x, y: lastPt.y, hold: hold })) return endDrawing();
      if (!hold) {
        dot.style.left = lastPt.x * 100 + "%";
        dot.style.top = lastPt.y * 100 + "%";
        dot.hidden = false;
      }
      clearTimeout(holdTimer);
      holdTimer = setTimeout(function () { pointLaser(true); }, 250);
    }

    function ensureSize() {
      var rect = canvas.getBoundingClientRect();
      if (rect.width > 10 && rect.height > 10 && (canvas.width !== Math.floor(rect.width) || canvas.height !== Math.floor(rect.height))) {
        canvas.width = Math.floor(rect.width);
        canvas.height = Math.floor(rect.height);
      }
    }

    function mapToPc(clientX, clientY) {
      var rect = canvas.getBoundingClientRect();
      var nx = Math.max(0, Math.min(1, (clientX - rect.left) / Math.max(1, rect.width)));
      var ny = Math.max(0, Math.min(1, (clientY - rect.top) / Math.max(1, rect.height)));
      if (!tabletFullScreen && !laserMode) {
        nx = 0.25 + nx * 0.5;
        ny = 0.2 + ny * 0.6;
      }
      return { x: nx, y: ny, lx: clientX - rect.left, ly: clientY - rect.top };
    }

    canvas.addEventListener("touchstart", function (e) {
      e.preventDefault();
      if (e.touches.length !== 1 || isReadOnly || activeMode !== "tablet") return endDrawing();
      if (!laserMode) ensureSize();
      drawing = true;
      var p = mapToPc(e.touches[0].clientX, e.touches[0].clientY);
      lastPt = p;
      if (laserMode) {
        laserStarted = performance.now();
        pointLaser(false);
      } else {
        sendWs({ type: "mouse_move", x: p.x, y: p.y });
        sendWs({ type: "mouse_btn", button: "left", action: "down" });
      }
    }, { passive: false });

    canvas.addEventListener("touchmove", function (e) {
      e.preventDefault();
      if (!drawing || e.touches.length !== 1) return endDrawing();
      var p = mapToPc(e.touches[0].clientX, e.touches[0].clientY);
      if (laserMode) {
        lastPt = p;
        return pointLaser(false);
      }
      var ctx = canvas.getContext("2d");
      if (lastPt) {
        ctx.strokeStyle = "#00e5ff";
        ctx.lineWidth = 3;
        ctx.lineCap = "round";
        ctx.beginPath();
        ctx.moveTo(lastPt.lx, lastPt.ly);
        ctx.lineTo(p.lx, p.ly);
        ctx.stroke();
      }
      lastPt = p;
      sendWs({ type: "mouse_move", x: p.x, y: p.y });
    }, { passive: false });

    endDrawing = function (e) {
      if (e) e.preventDefault();
      if (drawing) {
        if (laserMode && e?.type === "touchend") {
          var remaining = 180 - (performance.now() - laserStarted);
          if (remaining > 0) {
            clearTimeout(holdTimer);
            holdTimer = setTimeout(endDrawing, remaining);
            return;
          }
        }
        drawing = false;
        lastPt = null;
        if (laserMode) {
          clearTimeout(holdTimer);
          dot.hidden = true;
          sendWs({ type: "laser_hide" });
        } else {
          sendWs({ type: "mouse_btn", button: "left", action: "up" });
        }
      }
    };
    canvas.addEventListener("touchend", endDrawing, { passive: false });
    canvas.addEventListener("touchcancel", endDrawing, { passive: false });

    var present = document.getElementById("btnPresent");
    var notes = document.getElementById("presentNotes");
    var tools = document.getElementById("presentTools");
    function setLaserMode(enabled, presenting) {
      endDrawing();
      laserMode = enabled;
      var view = document.getElementById("view-tablet");
      view.classList.toggle("laser", laserMode);
      view.classList.toggle("presenting", !!presenting);
      present.setAttribute("aria-pressed", String(!!presenting));
      present.textContent = presenting ? "Kết thúc" : "Trình chiếu";
      tools.hidden = notes.hidden = !presenting;
      notes.open = false;
      updateScreenWakeLock();
      els.btnTabletLaserToggle.classList.toggle("active", laserMode);
      els.btnTabletLaserToggle.setAttribute("aria-pressed", String(laserMode));
      els.btnTabletLaserToggle.textContent = laserMode ? "Tắt laser" : "Bật laser";
      els.tabletTitle.textContent = laserMode ? "Giữ và rê trên ô lưới để chỉ trên laptop. Nhấc tay để ẩn." : "Vẽ và ký trên laptop";
      if (presenting) els.tabletTitle.textContent = "Chọn cửa sổ slide trên PC. Rê trên lưới để chỉ laser.";
    }
    present.onclick = function () { setLaserMode(tools.hidden, tools.hidden); };
    els.btnTabletLaserToggle.onclick = function () { setLaserMode(!laserMode); };
    resetTablet = function () {
      setLaserMode(false);
      document.getElementById("speakerNotes").value = "";
      canvas.getContext("2d").clearRect(0, 0, canvas.width, canvas.height);
    };
    els.btnKeepAwakeMob.onclick = function () {
      var enabled = !keepAwake;
      sendCommand({ type: "keep_awake", enabled: enabled }, function () {
        syncMobileServerStatus({ keepAwake: enabled });
        toast(enabled ? "PC sẽ không tự tắt màn hình!" : "Đã tắt chế độ giữ sáng PC");
      });
    };
    els.btnQuickOcr.onclick = function () {
      if (sendAction({ type: "ocr_quick" })) toast("Đang quét văn bản…");
    };
    els.btnTabletClear.onclick = function () {
      ensureSize();
      canvas.getContext("2d").clearRect(0, 0, canvas.width, canvas.height);
    };
    els.btnTabletZone.onclick = function () {
      tabletFullScreen = !tabletFullScreen;
      els.btnTabletZone.textContent = tabletFullScreen ? "Toàn màn hình" : "Vùng giữa";
    };
    els.btnTabletClick.onclick = function () {
      sendWs({ type: "mouse_btn", button: "left", action: "click" });
    };
  })();

  (function setupGamepad() {
    var stickBase = document.getElementById("gpStickBase");
    var stickKnob = document.getElementById("gpStickKnob");
    var aimPad = document.getElementById("gpAimPad");
    var btnGyro = document.getElementById("btnGpGyro");
    var gpMode = "wasd";
    var gyroEnabled = false;
    var stickKeys = [];
    var gyroKeys = [];
    var btnKeys = {};
    var aimLast = null;
    var gpButtonResetters = [];

    resetGamepadState = function () {
      stickKeys = [];
      gyroKeys = [];
      btnKeys = {};
      aimLast = null;
      if (stickKnob) stickKnob.style.transform = "translate(-50%, -50%)";
      for (var i = 0; i < gpButtonResetters.length; i++) gpButtonResetters[i]();
      sendWs({ type: "gamepad_release" });
    };

    function syncKeys(dx, dy) {
      var map = {};
      for (var i = 0; i < stickKeys.length; i++) map[stickKeys[i]] = true;
      for (var j = 0; j < gyroKeys.length; j++) map[gyroKeys[j]] = true;
      for (var k in btnKeys) { if (btnKeys[k]) map[k] = true; }
      sendWs({ type: "gamepad_keys", keys: Object.keys(map), dx: dx || 0, dy: dy || 0 });
    }

    function updateStick(clientX, clientY) {
      var r = stickBase.getBoundingClientRect();
      var cx = r.left + r.width / 2;
      var cy = r.top + r.height / 2;
      var maxR = r.width * 0.36;
      var dx = clientX - cx;
      var dy = clientY - cy;
      var dist = Math.hypot(dx, dy);
      if (dist > maxR) { dx = (dx / dist) * maxR; dy = (dy / dist) * maxR; }
      stickKnob.style.transform = "translate(calc(-50% + " + Math.round(dx) + "px), calc(-50% + " + Math.round(dy) + "px))";

      var nx = dx / maxR;
      var ny = dy / maxR;
      var dead = 0.28;
      var next = [];
      if (gpMode === "arrows") {
        if (ny < -dead) next.push("UP");
        if (ny > dead) next.push("DOWN");
        if (nx < -dead) next.push("LEFT");
        if (nx > dead) next.push("RIGHT");
      } else {
        if (ny < -dead) next.push("W");
        if (ny > dead) next.push("S");
        if (nx < -dead) next.push("A");
        if (nx > dead) next.push("D");
      }
      if (next.join(",") !== stickKeys.join(",")) {
        stickKeys = next;
        syncKeys(0, 0);
      }
    }

    stickBase.addEventListener("touchstart", function (e) {
      e.preventDefault();
      if (e.targetTouches[0]) updateStick(e.targetTouches[0].clientX, e.targetTouches[0].clientY);
    }, { passive: false });
    stickBase.addEventListener("touchmove", function (e) {
      e.preventDefault();
      if (e.targetTouches[0]) updateStick(e.targetTouches[0].clientX, e.targetTouches[0].clientY);
    }, { passive: false });
    function resetStick(e) {
      e.preventDefault();
      stickKnob.style.transform = "translate(-50%, -50%)";
      stickKeys = [];
      syncKeys(0, 0);
    }
    stickBase.addEventListener("touchend", resetStick, { passive: false });
    stickBase.addEventListener("touchcancel", resetStick, { passive: false });

    aimPad.addEventListener("touchstart", function (e) {
      e.preventDefault();
      if (e.targetTouches[0]) aimLast = { x: e.targetTouches[0].clientX, y: e.targetTouches[0].clientY };
    }, { passive: false });
    aimPad.addEventListener("touchmove", function (e) {
      e.preventDefault();
      if (!e.targetTouches[0] || !aimLast) return;
      var dx = Math.round((e.targetTouches[0].clientX - aimLast.x) * 2.5);
      var dy = Math.round((e.targetTouches[0].clientY - aimLast.y) * 2.5);
      aimLast = { x: e.targetTouches[0].clientX, y: e.targetTouches[0].clientY };
      if (dx !== 0 || dy !== 0) sendWs({ type: "mouse_delta", dx: dx, dy: dy });
    }, { passive: false });
    function endAim() { aimLast = null; }
    aimPad.addEventListener("touchend", endAim);
    aimPad.addEventListener("touchcancel", endAim);

    document.querySelectorAll("[data-gpkey]").forEach(function (el) {
      var key = el.getAttribute("data-gpkey");
      var keyDown = false;
      gpButtonResetters.push(function () { keyDown = false; });
      function releaseGpKey(e) {
        e.preventDefault();
        if (!keyDown) return;
        keyDown = false;
        btnKeys[key] = false;
        syncKeys(0, 0);
      }
      el.addEventListener("touchstart", function (e) {
        e.preventDefault();
        keyDown = true;
        btnKeys[key] = true;
        syncKeys(0, 0);
      }, { passive: false });
      el.addEventListener("touchend", releaseGpKey, { passive: false });
      el.addEventListener("touchcancel", releaseGpKey, { passive: false });
    });

    document.querySelectorAll("[data-gpmouse]").forEach(function (el) {
      var btn = el.getAttribute("data-gpmouse");
      var btnDown = false;
      gpButtonResetters.push(function () { btnDown = false; });
      function releaseGpMouse(e) {
        e.preventDefault();
        if (!btnDown) return;
        btnDown = false;
        sendWs({ type: "mouse_btn", button: btn, action: "up" });
      }
      el.addEventListener("touchstart", function (e) {
        e.preventDefault();
        btnDown = true;
        sendWs({ type: "mouse_btn", button: btn, action: "down" });
      }, { passive: false });
      el.addEventListener("touchend", releaseGpMouse, { passive: false });
      el.addEventListener("touchcancel", releaseGpMouse, { passive: false });
    });

    document.querySelectorAll("[data-gpmode]").forEach(function (b) {
      b.onclick = function () {
        document.querySelectorAll("[data-gpmode]").forEach(function (x) { x.classList.remove("active"); });
        b.classList.add("active");
        gpMode = b.getAttribute("data-gpmode");
        stickKeys = [];
        gyroKeys = [];
        syncKeys(0, 0);
      };
    });

    function onOrient(ev) {
      if (!gyroEnabled || activeMode !== "gamepad") return;
      var tilt = typeof ev.gamma === "number" ? ev.gamma : 0;
      if (window.innerWidth > window.innerHeight && typeof ev.beta === "number") {
        tilt = ev.beta; // Landscape steering
      }
      var nextGyro = [];
      var leftKey = gpMode === "arrows" ? "LEFT" : "A";
      var rightKey = gpMode === "arrows" ? "RIGHT" : "D";
      if (tilt < -14) nextGyro.push(leftKey);
      else if (tilt > 14) nextGyro.push(rightKey);

      if (nextGyro.join(",") !== gyroKeys.join(",")) {
        gyroKeys = nextGyro;
        syncKeys(0, 0);
      }
    }

    btnGyro.onclick = function () {
      if (!gyroEnabled) {
        if (typeof DeviceOrientationEvent !== "undefined" && typeof DeviceOrientationEvent.requestPermission === "function") {
          DeviceOrientationEvent.requestPermission().then(function (st) {
            if (st === "granted") {
              gyroEnabled = true;
              window.addEventListener("deviceorientation", onOrient);
              btnGyro.classList.add("active");
              btnGyro.textContent = "📐 Gyro: BẬT";
            } else {
              toast("Cần cấp quyền cảm biến chuyển động!");
            }
          });
        } else {
          gyroEnabled = true;
          window.addEventListener("deviceorientation", onOrient);
          btnGyro.classList.add("active");
          btnGyro.textContent = "📐 Gyro: BẬT";
        }
      } else {
        gyroEnabled = false;
        gyroKeys = [];
        window.removeEventListener("deviceorientation", onOrient);
        btnGyro.classList.remove("active");
        btnGyro.textContent = "📐 Gyro: Tắt";
        syncKeys(0, 0);
      }
    };
  })();

  function clearPrivateData() {
    toggleMore(false);
    if (dockDialog.open) dockDialog.close();
    resetTablet();
    replaceClip("");
    enqueue.clear();
    els.mobilePhotoOcrInput.value = "";
    els.photoOcrStatus.textContent = "";
    els.aiCopilotOverlay.style.display = "none";
    els.aiCopilotResult.value = els.aiCopilotQ.value = "";
    els.remoteTextInput.value = els.tpTextInput.value = "";
    els.mobileSharedList.textContent = "";
    deckButtons = [];
    renderMobileDeck();
  }
  function applyReadOnlyUi() {
    els.mStatusText.textContent = isReadOnly ? "Chỉ xem" : "Điều khiển";
    els.bottomDock.style.display = isReadOnly ? "none" : "";
    if (isReadOnly) {
      endSessionMedia();
      clearPrivateData();
      if (activeMode !== "screen") document.querySelector('[data-mode="screen"]').click();
      els.kbdDrawer.style.display = "none";
      els.tableProfileDrawer.style.display = "none";
      els.remoteCursor.style.display = "none";
    }
    ["btnVoiceCmd", "btnQuickOcr", "btnMobileAiCopilot", "btnToggleKeyboard", "btnDragMode", "btnRightClickQuick", "btnSwitchMonitor", "btnOnScreenTrackpad", "btnScrollMode", "btnFocusWindow", "edgeScrollStrip", "fsTrackpadBtn", "fsScrollBtn", "fsKbdBtn", "btnTableSetup"].forEach(function (id) {
      var el = document.getElementById(id);
      if (el) el.style.display = isReadOnly ? "none" : "";
    });
  }

  if (els.btnMobileAiCopilot) {
    els.btnMobileAiCopilot.onclick = function () {
      els.aiCopilotOverlay.style.display = "grid";
    };
  }
  if (els.btnAiCopilotClose) {
    els.btnAiCopilotClose.onclick = function () { els.aiCopilotOverlay.style.display = "none"; };
  }
  if (els.btnAiCopilotRun) {
    els.btnAiCopilotRun.onclick = function () {
      var sent = sendAction({ type: "ai_copilot", question: els.aiCopilotQ.value });
      els.aiCopilotStatus.textContent = sent ? "⏳ Đang phân tích màn hình…" : "Chưa gửi được câu hỏi.";
    };
  }
  if (els.btnAiCopilotCopy) {
    els.btnAiCopilotCopy.onclick = function () {
      copyText(els.aiCopilotResult.value);
    };
  }
  if (els.btnAiCopilotType) {
    els.btnAiCopilotType.onclick = function () {
      var v = (els.aiCopilotResult.value || "").trim();
      if (!v) return;
      sendCommand({ type: "key_text", text: v }, function () { toast("⌨️ Đã gõ sang PC!"); });
    };
  }

  var tpTimer = null;
  function stopTeleprompterUi() {
    if (tpTimer) { clearInterval(tpTimer); tpTimer = null; }
    if (els.teleprompterOverlay) els.teleprompterOverlay.style.display = "none";
  }
  function handleTeleprompterMsg(msg) {
    if (!msg.running || !msg.text) {
      stopTeleprompterUi();
      return;
    }
    if (els.teleprompterBody) els.teleprompterBody.textContent = msg.text;
    if (els.teleprompterOverlay) els.teleprompterOverlay.style.display = "block";
    if (els.teleprompterBox) els.teleprompterBox.scrollTop = 0;
    if (tpTimer) clearInterval(tpTimer);
    var pxPerTick = Math.max(1, Math.round((msg.speed || 40) / 15));
    tpTimer = setInterval(function () {
      if (els.teleprompterBox) els.teleprompterBox.scrollTop += pxPerTick;
    }, 33);
  }
  if (els.teleprompterClose) {
    els.teleprompterClose.onclick = function () {
      stopTeleprompterUi();
      sendWs({ type: "teleprompter_stop" });
    };
  }

  els.btnVoiceCmd.onclick = function () {
    if (activeVoiceRec) {
      try { activeVoiceRec.stop(); } catch (e) {}
      activeVoiceRec = null;
      els.btnVoiceCmd.classList.remove("active");
      els.btnVoiceCmd.textContent = "🎙️ Nói";
      toast("Đã tắt micro nhận giọng nói.");
      return;
    }
    var SR = window.SpeechRecognition || window.webkitSpeechRecognition;
    if (!SR) {
      toast("Trình duyệt này chưa hỗ trợ nhận diện giọng nói Web Speech API.");
      return;
    }
    var rec = new SR();
    activeVoiceRec = rec;
    rec.lang = "vi-VN";
    rec.interimResults = false;
    rec.maxAlternatives = 1;
    els.btnVoiceCmd.classList.add("active");
    els.btnVoiceCmd.textContent = "🎙️ Đang nghe...";
    rec.onresult = function (e) {
      var said = (e.results[0] && e.results[0][0] && e.results[0][0].transcript) ? e.results[0][0].transcript.trim() : "";
      var low = said.toLowerCase();
      if (!said || activeVoiceRec !== rec) return;
      var power = /^(?:ra lệnh\s+)?(?:hẹn\s+)?(tắt màn hình|khóa máy|khoá máy|ngủ|sleep|tắt máy)(?:\s+(?:sau\s+)?(\d+)\s*(?:phút|min))?[.!?]?$/.test(low) ||
        /^(?:ra lệnh\s+)?hẹn\s+\d+\s*(?:phút|min)\s+(tắt màn hình|khóa máy|khoá máy|ngủ|sleep|tắt máy)[.!?]?$/.test(low);
      if (power) {
        if (confirm("Xác nhận lệnh nguồn trên Laptop “" + said + "”?")) {
          sendAction({ type: "voice_intent", text: said, confirmed: true });
        }
      } else if (/^(ra lệnh\s+.+|chụp màn hình|tăng âm(?: lượng)?|giảm âm(?: lượng)?|tạm dừng|phát nhạc|mở (?:youtube|facebook|google))[.!?]?$/.test(low)) {
        sendAction({ type: "voice_intent", text: said });
      } else {
        sendCommand({ type: "key_text", text: said + " " }, function () { toast("🎙️ " + said); });
      }
    };
    rec.onerror = function (err) { toast("Lỗi mic: " + (err.error || "Không nghe được")); };
    rec.onend = function () {
      if (activeVoiceRec !== rec) return;
      activeVoiceRec = null;
      els.btnVoiceCmd.classList.remove("active");
      els.btnVoiceCmd.textContent = "🎙️ Nói";
    };
    rec.start();
  };

  els.mobilePhotoOcrInput.onchange = function () {
    var f = els.mobilePhotoOcrInput.files && els.mobilePhotoOcrInput.files[0];
    if (!f || isReadOnly || manualDisconnected) return;
    var requestSession = session;
    els.mobilePhotoOcrInput.value = "";
    els.photoOcrStatus.textContent = "Đang gửi ảnh và nhận diện chữ trên máy tính…";
    fetch("/api/handoff/photo-ocr?name=" + encodeURIComponent(f.name) + "&pin=" + encodeURIComponent(pin), {
      method: "POST",
      body: f
    }).then(async function (r) {
      var res = await r.json();
      if (requestSession !== session || isReadOnly) return;
      if (!r.ok || res.ok !== true || !res.saved) throw new Error(res.error || "HTTP " + r.status);
      if (res.text) {
        syncClipboard(res.text);
        els.photoOcrStatus.textContent = "✓ Đã lưu " + res.saved + ". Xem chữ trong Bộ nhớ tạm.";
        toast("🧠 Đã tách chữ từ ảnh!");
      } else {
        els.photoOcrStatus.textContent = "Đã lưu " + (res.saved || "ảnh") + " (không nhận diện được chữ).";
      }
    }).catch(function (err) {
      if (requestSession === session && !isReadOnly) els.photoOcrStatus.textContent = "Không xác nhận được việc lưu ảnh. " + err.message;
    });
  };

  els.btnMobileOpenUrlOnPc.onclick = function () {
    var txt = (els.mobileClipText.value || "").trim();
    if (!/^https?:\/\//i.test(txt)) {
      toast("Hãy dán link http:// hoặc https:// vào ô trên trước!");
      return;
    }
    sendCommand({ type: "handoff_open_url", url: txt }, function () {
      toast("🌐 Đã mở liên kết trên máy tính.");
    });
  };

  document.querySelectorAll("[data-mpwr]").forEach(function (b) {
    b.onclick = function () {
      var act = b.getAttribute("data-mpwr");
      if (!/^\d+$/.test(b.dataset.mmins)) return toast("Thời gian không hợp lệ.");
      var mins = Number(b.dataset.mmins);
      if (!confirm("Xác nhận " + b.textContent.trim() + "?")) return;
      sendCommand({ type: "power_timer", action: act, minutes: mins, confirmed: true }, function () {
        toast(mins > 0 ? ("⏰ Hẹn giờ " + act + " sau " + mins + " phút") : ("PC đã nhận lệnh " + act));
      });
    };
  });
  els.btnMobileCancelPwr.onclick = function () {
    sendCommand({ type: "power_timer", cancel: true }, function () { toast("Đã hủy hẹn giờ nguồn!"); });
  };

  var tableProf = {
    displayMode: "mirror",
    orientation: "portrait",
    deskSide: "right",
    readingPreset: "fit",
    zoomScale: 1.0
  };

  function applySavedLocalTableProfile() {
    try {
      var raw = localStorage.getItem("nexlink_table_profile");
      if (raw) applyTableProfileUi(JSON.parse(raw));
    } catch (e) {}
  }

  function applyTableProfileUi(p) {
    if (!p) return;
    if (p.DisplayMode || p.displayMode) tableProf.displayMode = p.DisplayMode || p.displayMode;
    if (p.Orientation || p.orientation) tableProf.orientation = p.Orientation || p.orientation;
    if (p.DeskSide || p.deskSide) tableProf.deskSide = p.DeskSide || p.deskSide;
    if (p.ReadingPreset || p.readingPreset) tableProf.readingPreset = p.ReadingPreset || p.readingPreset;
    if (typeof p.ZoomScale === "number" || typeof p.zoomScale === "number") {
      tableProf.zoomScale = p.ZoomScale || p.zoomScale || 1.0;
    }

    document.querySelectorAll("[data-ori]").forEach(function (b) {
      b.classList.toggle("active", b.getAttribute("data-ori") === tableProf.orientation);
    });
    document.querySelectorAll("[data-side]").forEach(function (b) {
      b.classList.toggle("active", b.getAttribute("data-side") === tableProf.deskSide);
    });
    document.querySelectorAll("[data-read]").forEach(function (b) {
      b.classList.toggle("active", b.getAttribute("data-read") === tableProf.readingPreset);
    });

    if (els.edgeScrollStrip) {
      els.edgeScrollStrip.style.left = tableProf.deskSide === "left" ? "auto" : "";
      els.edgeScrollStrip.style.right = tableProf.deskSide === "left" ? "6px" : "";
    }

    var targetZoom = tableProf.readingPreset === "large_text" ? Math.max(1.45, tableProf.zoomScale || 1.45) : (tableProf.zoomScale || 1.0);
    if (Math.abs(zoomScale - targetZoom) > 0.05) {
      zoomScale = targetZoom;
      panX = 0;
      panY = 0;
      applyCanvasTransform();
    }
    if (screen && screen.orientation && screen.orientation.lock && document.fullscreenElement) {
      try { screen.orientation.lock(tableProf.orientation === "landscape" ? "landscape" : "portrait"); } catch (e) {}
    }

    try { localStorage.setItem("nexlink_table_profile", JSON.stringify(tableProf)); } catch (e) {}
  }

  function saveTableProfile(changes) {
    var profile = Object.assign({}, tableProf, changes);
    sendCommand(Object.assign({ type: "display_profile_save", device: deviceKey }, profile), function () {
      applyTableProfileUi(profile);
      toast("Đã lưu hồ sơ màn hình.");
    });
  }

  function syncMobileServerStatus(s) {
    if (!s) return;
    if (s.version) els.mVersion.textContent = "v" + s.version;
    if (s.replay) renderReplay(s.replay);
    if (s.monitors) monitorCount = s.monitors.length;
    if (typeof s.stream?.paused === "boolean" && streamPaused !== s.stream.paused) {
      streamPaused = s.stream.paused;
      if (streamPaused) {
        cancelScreenTouch();
        waitForFrame(true);
      } else if (activeMode === "screen") {
        waitForFrame(true);
        sendWs({ type: "request_keyframe" });
      }
    }
    if (s.stream && Number.isInteger(s.stream.monitorIndex)) currentMonitor = s.stream.monitorIndex;
    if (s.powerTimer) renderPowerTimer(s.powerTimer);
    if (s.stream && typeof s.stream.focusWindow === "boolean") {
      focusWindow = s.stream.focusWindow;
      if (els.btnFocusWindow) els.btnFocusWindow.classList.toggle("active", focusWindow);
    }
    if (typeof s.keepAwake === "boolean") {
      keepAwake = s.keepAwake;
      if (els.btnKeepAwakeMob) {
        els.btnKeepAwakeMob.classList.toggle("active", keepAwake);
        els.btnKeepAwakeMob.textContent = keepAwake ? "☀ Giữ PC sáng: BẬT" : "☀ Giữ PC sáng";
      }
    }
  }

  function renderMobileExtended(ext) {
    if (!ext) return;
    var isExt = ext.mode === "extend";
    if (els.mobExtendStatusText) {
      if (!isExt) els.mobExtendStatusText.textContent = "Chế độ: 🪞 Chiếu bản sao";
      else if (ext.pinWindowActive && ext.pinnedTitle) els.mobExtendStatusText.textContent = "📌 Ghim: " + ext.pinnedTitle.slice(0, 20);
      else els.mobExtendStatusText.textContent = "🖥️+ Đang mở rộng màn phụ";
    }
    if (els.btnMobMirror) els.btnMobMirror.classList.toggle("active", !isExt);
    if (els.btnMobExtend) els.btnMobExtend.classList.toggle("active", isExt);
    if (els.btnMobStopExtend) els.btnMobStopExtend.style.display = isExt ? "inline-block" : "none";
    if (els.btnTableSetup) els.btnTableSetup.classList.toggle("active", isExt);
  }

  if (els.btnTableSetup && els.tableProfileDrawer) {
    els.btnTableSetup.onclick = function () {
      var show = els.tableProfileDrawer.style.display === "none";
      els.tableProfileDrawer.style.display = show ? "flex" : "none";
    };
  }
  function changeDisplayMode(mode) {
    sendCommand({ type: "display_mode", mode: mode, stop: mode === "mirror" }, function () {
      saveTableProfile({ displayMode: mode });
    });
  }
  els.btnMobMirror.onclick = els.btnMobStopExtend.onclick = function () { changeDisplayMode("mirror"); };
  els.btnMobExtend.onclick = function () { changeDisplayMode("extend"); };
  if (els.btnMobShuttle) {
    els.btnMobShuttle.onclick = function () {
      sendAction({ type: "display_shuttle" });
    };
  }
  if (els.btnMobRescue) {
    els.btnMobRescue.onclick = function () {
      sendAction({ type: "display_rescue" });
    };
  }
  document.querySelectorAll("[data-ori]").forEach(function (b) {
    b.onclick = function () {
      saveTableProfile({ orientation: b.getAttribute("data-ori") });
    };
  });
  document.querySelectorAll("[data-side]").forEach(function (b) {
    b.onclick = function () {
      saveTableProfile({ deskSide: b.getAttribute("data-side") });
    };
  });
  document.querySelectorAll("[data-read]").forEach(function (b) {
    b.onclick = function () {
      var mode = b.getAttribute("data-read");
      saveTableProfile({ readingPreset: mode, zoomScale: mode === "large_text" ? 1.5 : 1.0 });
    };
  });

  verifyPinAndConnect(pin);
})();
