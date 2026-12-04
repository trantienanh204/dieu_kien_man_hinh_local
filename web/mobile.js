(function () {
  "use strict";

  var params = new URLSearchParams(location.search);
  var pin = params.get("pin") || localStorage.getItem("nexlink_pin") || "";
  var connectMode = params.get("mode") || "";
  var isReadOnly = false;
  var ws = null;
  var activeMode = "screen";
  var dragMode = false;
  var hudCollapsed = false;
  var currentMonitor = 0;
  var monitorCount = 1;
  var pcFrameCount = 0;
  var pcFpsTimer = Date.now();
  var castStream = null;
  var castTimer = null;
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
  var focusWindow = false;
  var onScreenTrackpad = false;

  var els = {
    pinOverlay: document.getElementById("pinOverlay"),
    pinInput: document.getElementById("pinInput"),
    pinPromptText: document.getElementById("pinPromptText"),
    btnPinSubmit: document.getElementById("btnPinSubmit"),
    hudTop: document.getElementById("hudTop"),
    bottomDock: document.getElementById("bottomDock"),
    screenToolbar: document.getElementById("screenToolbar"),
    btnHudCollapse: document.getElementById("btnHudCollapse"),
    btnHudExpand: document.getElementById("btnHudExpand"),
    btnMobileDisconnect: document.getElementById("btnMobileDisconnect"),
    mWsDot: document.getElementById("mWsDot"),
    mStatusText: document.getElementById("mStatusText"),
    mLatencyPill: document.getElementById("mLatencyPill"),
    mFpsPill: document.getElementById("mFpsPill"),
    pcCanvas: document.getElementById("pcCanvas"),
    screenWrap: document.getElementById("screenWrap"),
    touchRipple: document.getElementById("touchRipple"),
    btnToggleKeyboard: document.getElementById("btnToggleKeyboard"),
    kbdDrawer: document.getElementById("kbdDrawer"),
    remoteTextInput: document.getElementById("remoteTextInput"),
    btnSendText: document.getElementById("btnSendText"),
    btnDragMode: document.getElementById("btnDragMode"),
    btnRightClickQuick: document.getElementById("btnRightClickQuick"),
    btnSwitchMonitor: document.getElementById("btnSwitchMonitor"),
    btnMobileFullscreen: document.getElementById("btnMobileFullscreen"),
    btnZoomCycle: document.getElementById("btnZoomCycle"),
    btnFollowCursor: document.getElementById("btnFollowCursor"),
    btnFocusWindow: document.getElementById("btnFocusWindow"),
    btnOnScreenTrackpad: document.getElementById("btnOnScreenTrackpad"),
    btnToggleAudio: document.getElementById("btnToggleAudio"),
    btnVoiceCmd: document.getElementById("btnVoiceCmd"),
    btnQuickOcr: document.getElementById("btnQuickOcr"),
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
    authRejected = false;
    fetch("/api/auth", {
      method: "POST",
      headers: { "Content-Type": "application/json" },
      body: JSON.stringify({ pin: candidatePin, mode: connectMode })
    })
      .then(function (r) { return r.json(); })
      .then(function (res) {
        if (res.ok) {
          pin = candidatePin;
          isReadOnly = !!res.readOnly;
          if (!isReadOnly) localStorage.setItem("nexlink_pin", pin);
          els.pinOverlay.style.display = "none";
          connectWs();
        } else {
          authRejected = true;
          els.pinOverlay.style.display = "grid";
          els.pinPromptText.textContent = "Mã PIN không đúng hoặc đã đổi trên Laptop — nhập lại PIN mới!";
        }
      })
      .catch(function () {
        els.pinOverlay.style.display = "grid";
      });
  }

  function connectWs() {
    manualDisconnected = false;
    authRejected = false;
    if (ws) { try { ws.close(); } catch (e) {} }
    var proto = location.protocol === "https:" ? "wss://" : "ws://";
    var modePart = connectMode ? ("&mode=" + encodeURIComponent(connectMode)) : "";
    var url = proto + location.host + "/ws?role=mobile&device=" + encodeURIComponent(deviceLabel()) + "&pin=" + encodeURIComponent(pin) + modePart;
    ws = new WebSocket(url);
    ws.binaryType = "arraybuffer";

    ws.onopen = function () {
      els.mWsDot.classList.remove("off");
      els.mStatusText.textContent = isReadOnly ? "👁️ Đang xem Laptop (Chỉ xem)" : "Đã kết nối Laptop";
      sendWs({ type: "stream_pref", wantsStream: activeMode === "screen", focusWindow: focusWindow });
      sendWs({ type: "audio_pref", wantsAudio: wantsAudio });
      if (!isReadOnly) refreshSharedFiles();
    };

    ws.onclose = function () {
      els.mWsDot.classList.add("off");
      if (manualDisconnected || authRejected) {
        els.mStatusText.textContent = authRejected ? "Cần nhập lại mã PIN" : "Đã ngắt kết nối";
        return;
      }
      els.mStatusText.textContent = "Mất kết nối, đang thử lại...";
      setTimeout(connectWs, 1800);
    };

    ws.onmessage = function (ev) {
      if (typeof ev.data === "string") {
        var msg = JSON.parse(ev.data);
        if (msg.type === "auth_error") {
          authRejected = true;
          localStorage.removeItem("nexlink_pin");
          els.pinOverlay.style.display = "grid";
          els.pinPromptText.textContent = "PIN sai hoặc đã đổi trên Laptop — nhập PIN mới!";
          try { ws.close(); } catch (e) {}
          return;
        }
        if (msg.type === "kicked") {
          disconnectSession(msg.reason || "Đã ngắt kết nối từ Laptop.");
          return;
        }
        if (msg.type === "welcome") {
          isReadOnly = !!msg.readOnly;
          applyReadOnlyUi();
          if (msg.status && msg.status.monitors) monitorCount = msg.status.monitors.length;
          if (msg.status && msg.status.stream) currentMonitor = msg.status.stream.monitorIndex || 0;
          if (typeof msg.clipboard === "string") els.mobileClipText.value = msg.clipboard;
          if (msg.deckButtons) { deckButtons = msg.deckButtons; renderMobileDeck(); }
          if (msg.activeWindow) {
            activeAppProfile = msg.activeWindow.Profile || "Default";
            els.mActiveAppPill.textContent = "App: " + (msg.activeWindow.ProcessName || "Default");
            renderMobileDeck();
          }
        } else if (msg.type === "power_timer") {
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
          var rtt = Math.round(performance.now() - msg.t);
          els.mLatencyPill.textContent = rtt + " ms";
        } else if (msg.type === "cursor") {
          if (followCursor && zoomScale > 1.05 && els.pcCanvas.offsetWidth > 0) {
            panX = (0.5 - msg.x) * (els.pcCanvas.offsetWidth * zoomScale);
            panY = (0.5 - msg.y) * (els.pcCanvas.offsetHeight * zoomScale);
            applyCanvasTransform();
          }
        } else if (msg.type === "clipboard_update") {
          els.mobileClipText.value = msg.text || "";
        } else if (msg.type === "ocr_result") {
          if (msg.text) {
            els.mobileClipText.value = msg.text;
            toast("🧠 Đã quét chữ & lưu vào tab Clip!");
          } else {
            toast(msg.error || "Không tìm thấy chữ trên màn hình PC.");
          }
        } else if (msg.type === "files_updated") {
          refreshSharedFiles();
        }
        return;
      }

      var buf = new Uint8Array(ev.data);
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
    if (ws && ws.readyState === 1) {
      ws.send(JSON.stringify(obj));
    }
  }

  setInterval(function () {
    if (ws && ws.readyState === 1) {
      sendWs({ type: "ping", t: performance.now() });
    }
  }, 2000);

  function renderLaptopFrame(jpegBytes) {
    var blob = new Blob([jpegBytes], { type: "image/jpeg" });
    var url = URL.createObjectURL(blob);
    var img = new Image();
    img.onload = function () {
      var c = els.pcCanvas;
      if (c.width !== img.width || c.height !== img.height) {
        c.width = img.width;
        c.height = img.height;
      }
      c.getContext("2d").drawImage(img, 0, 0);
      URL.revokeObjectURL(url);

      pcFrameCount++;
      var now = Date.now();
      if (now - pcFpsTimer >= 1000) {
        els.mFpsPill.textContent = pcFrameCount + " fps";
        pcFrameCount = 0;
        pcFpsTimer = now;
      }
    };
    img.src = url;
  }

  function renderLaptopTile(pkt) {
    var fullW = pkt[1] | (pkt[2] << 8);
    var fullH = pkt[3] | (pkt[4] << 8);
    var tx = pkt[5] | (pkt[6] << 8);
    var ty = pkt[7] | (pkt[8] << 8);
    var tw = pkt[9] | (pkt[10] << 8);
    var th = pkt[11] | (pkt[12] << 8);
    var blob = new Blob([pkt.subarray(13)], { type: "image/jpeg" });
    var url = URL.createObjectURL(blob);
    var img = new Image();
    img.onload = function () {
      var c = els.pcCanvas;
      if (c.width !== fullW || c.height !== fullH) {
        c.width = fullW;
        c.height = fullH;
      }
      c.getContext("2d").drawImage(img, tx, ty, tw, th);
      URL.revokeObjectURL(url);

      pcFrameCount++;
      var now = Date.now();
      if (now - pcFpsTimer >= 1000) {
        els.mFpsPill.textContent = pcFrameCount + " fps";
        pcFrameCount = 0;
        pcFpsTimer = now;
      }
    };
    img.src = url;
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
  }

  // Touch-to-Mouse + Pinch-to-Zoom + Pan + On-Screen Trackpad on Remote Screen Canvas
  (function setupScreenTouch() {
    var lastTap = 0;
    var pressTimer = null;
    var longPressed = false;
    var isDragging = false;
    var startX = 0, startY = 0, prevX = 0, prevY = 0, movedDist = 0;
    var pinchStartDist = 0, pinchStartZoom = 1, twoFingerMidY = null, twoFingerMidX = null;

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

    els.pcCanvas.addEventListener("touchstart", function (e) {
      e.preventDefault();
      if (e.touches.length === 2) {
        clearTimeout(pressTimer);
        isDragging = false;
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
      var t = e.touches[0];
      startX = prevX = t.clientX;
      startY = prevY = t.clientY;
      movedDist = 0;
      longPressed = false;

      if (onScreenTrackpad) return;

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
        if (pinchStartDist > 10 && Math.abs(curDist - pinchStartDist) > 12) {
          zoomScale = Math.max(1.0, Math.min(4.0, pinchStartZoom * (curDist / pinchStartDist)));
          if (twoFingerMidX !== null) {
            panX += (midX - twoFingerMidX);
            panY += (midY - twoFingerMidY);
          }
          applyCanvasTransform();
        } else if (zoomScale <= 1.02 && twoFingerMidY !== null) {
          var dy = midY - twoFingerMidY;
          if (Math.abs(dy) > 3) sendWs({ type: "mouse_wheel", dy: Math.round(dy * 2.5), dx: 0 });
        } else if (zoomScale > 1.02 && twoFingerMidX !== null) {
          panX += (midX - twoFingerMidX);
          panY += (midY - twoFingerMidY);
          applyCanvasTransform();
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

      if (onScreenTrackpad) {
        if (Math.abs(dx) > 0 || Math.abs(dy) > 0) {
          sendWs({ type: "mouse_delta", dx: Math.round(dx * 2.1), dy: Math.round(dy * 2.1) });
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
      if (e.touches.length > 0) return;

      if (isDragging) {
        isDragging = false;
        sendWs({ type: "mouse_btn", button: "left", action: "up" });
        return;
      }
      if (longPressed || e.changedTouches.length === 0) return;
      if (movedDist >= 12) return; // Was pan or trackpad slide

      var ct = e.changedTouches[0];
      showRipple(ct.clientX, ct.clientY);
      if (!onScreenTrackpad) {
        var pos = normCoords(ct.clientX, ct.clientY);
        if (pos) sendWs({ type: "mouse_move", x: pos.x, y: pos.y });
      }
      var now = Date.now();
      if (now - lastTap < 270) {
        sendWs({ type: "mouse_btn", button: "left", action: "double" });
        lastTap = 0;
      } else {
        sendWs({ type: "mouse_btn", button: "left", action: "click" });
        lastTap = now;
      }
    }, { passive: false });
  })();

  // Precision Trackpad
  (function setupTrackpad() {
    var lastX = null;
    var lastY = null;
    var moved = false;
    var fingerCount = 0;
    var twoY = null;

    els.trackpadSurface.addEventListener("touchstart", function (e) {
      e.preventDefault();
      fingerCount = e.touches.length;
      moved = false;
      if (fingerCount === 1) {
        lastX = e.touches[0].clientX;
        lastY = e.touches[0].clientY;
      } else if (fingerCount === 2) {
        twoY = (e.touches[0].clientY + e.touches[1].clientY) / 2;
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
        if (fingerCount === 2) sendWs({ type: "mouse_btn", button: "right", action: "click" });
        else if (fingerCount === 1) sendWs({ type: "mouse_btn", button: "left", action: "click" });
      }
      if (e.touches.length === 0) {
        lastX = null; lastY = null; twoY = null; fingerCount = 0;
      }
    }, { passive: false });
  })();

  // Phone -> Laptop Mirror / Camera Streamer
  function checkHttpsWarning() {
    var secure = location.protocol === "https:" || location.hostname === "localhost" || location.hostname === "127.0.0.1";
    els.httpsWarnBox.style.display = secure ? "none" : "block";
  }

  function startCast(mode) {
    stopCast();
    if (!navigator.mediaDevices) {
      toast("Trình duyệt chặn media trên HTTP thường. Hãy bật HTTPS LAN trên Laptop!");
      checkHttpsWarning();
      return;
    }

    var promise = mode === "screen"
      ? (navigator.mediaDevices.getDisplayMedia ? navigator.mediaDevices.getDisplayMedia({ video: { frameRate: 24 }, audio: false }) : Promise.reject(new Error("Thiết bị không hỗ trợ chia sẻ màn hình web")))
      : navigator.mediaDevices.getUserMedia({ video: { facingMode: mode === "front" ? "user" : "environment", width: { ideal: 1280 }, height: { ideal: 720 } }, audio: false });

    promise.then(function (stream) {
      castStream = stream;
      els.castVideo.srcObject = stream;
      els.btnCastStop.style.display = "inline-block";
      els.castStatusText.textContent = "Đang truyền trực tiếp lên Laptop...";
      sendWs({ type: "phone_mirror_meta", active: true, source: mode });

      var c = els.castCanvas;
      var ctx = c.getContext("2d");
      castTimer = setInterval(function () {
        if (!ws || ws.readyState !== 1 || !els.castVideo.videoWidth) return;
        var vw = els.castVideo.videoWidth;
        var vh = els.castVideo.videoHeight;
        var maxW = 960;
        var w = vw > maxW ? maxW : vw;
        var h = Math.round(vh * (w / vw));
        if (c.width !== w || c.height !== h) { c.width = w; c.height = h; }
        ctx.drawImage(els.castVideo, 0, 0, w, h);
        c.toBlob(function (blob) {
          if (!blob || !ws || ws.readyState !== 1) return;
          blob.arrayBuffer().then(function (arrBuf) {
            var jpg = new Uint8Array(arrBuf);
            var pkt = new Uint8Array(9 + jpg.length);
            pkt[0] = 0x02;
            pkt[1] = w & 0xff; pkt[2] = (w >> 8) & 0xff;
            pkt[3] = h & 0xff; pkt[4] = (h >> 8) & 0xff;
            pkt.set(jpg, 9);
            ws.send(pkt);
          });
        }, "image/jpeg", 0.65);
      }, 66);

      stream.getVideoTracks()[0].onended = stopCast;
    }).catch(function (err) {
      toast("Không mở được luồng: " + (err && err.message ? err.message : err));
    });
  }

  function stopCast() {
    if (castTimer) { clearInterval(castTimer); castTimer = null; }
    if (castStream) {
      castStream.getTracks().forEach(function (t) { t.stop(); });
      castStream = null;
    }
    els.castVideo.srcObject = null;
    els.btnCastStop.style.display = "none";
    els.castStatusText.textContent = "Đã dừng phát luồng.";
    sendWs({ type: "phone_mirror_meta", active: false });
  }

  function refreshSharedFiles() {
    fetch("/api/files?pin=" + encodeURIComponent(pin))
      .then(function (r) { return r.json(); })
      .then(function (data) {
        var list = data.shared || [];
        if (!list.length) {
          els.mobileSharedList.innerHTML = '<div class="upload-status">Chưa có file nào được chia sẻ từ Laptop.</div>';
          return;
        }
        els.mobileSharedList.innerHTML = "";
        list.forEach(function (f) {
          var row = document.createElement("div");
          row.className = "m-file-row";
          row.innerHTML = "<span>" + f.Name + "</span>" +
            "<a class='m-btn m-btn-glass' href='/api/files/download?bucket=shared&name=" + encodeURIComponent(f.Name) + "&pin=" + encodeURIComponent(pin) + "'>Tải về</a>";
          els.mobileSharedList.appendChild(row);
        });
      });
  }

  function disconnectSession(reason) {
    manualDisconnected = true;
    stopCast();
    if (ws) { try { ws.close(); } catch (e) {} ws = null; }
    localStorage.removeItem("nexlink_pin");
    pin = "";
    els.pinInput.value = "";
    els.pinPromptText.textContent = reason || "Đã ngắt kết nối. Nhập PIN để kết nối lại hoặc quét mã QR trên Laptop khác.";
    els.pinOverlay.style.display = "grid";
  }

  els.btnMobileDisconnect.onclick = function () {
    disconnectSession("Đã thoát phiên kết nối. Nhập PIN mới hoặc quét QR máy khác.");
  };

  // UI Event Wiring
  els.btnPinSubmit.onclick = function () { verifyPinAndConnect(els.pinInput.value.trim()); };

  document.querySelectorAll(".dock-btn").forEach(function (btn) {
    btn.onclick = function () {
      if (activeMode === "gamepad") sendWs({ type: "gamepad_release" });
      activeMode = btn.getAttribute("data-mode");
      document.querySelectorAll(".dock-btn").forEach(function (b) { b.classList.remove("active"); });
      document.querySelectorAll(".mode-view").forEach(function (v) { v.classList.remove("active"); });
      btn.classList.add("active");
      document.getElementById("view-" + activeMode).classList.add("active");
      sendWs({ type: "stream_pref", wantsStream: activeMode === "screen" });
      if (activeMode === "cast") checkHttpsWarning();
      if (activeMode === "files") refreshSharedFiles();
    };
  });

  els.btnHudCollapse.onclick = function () {
    hudCollapsed = true;
    els.hudTop.style.display = "none";
    els.bottomDock.style.display = "none";
    els.screenToolbar.style.display = "none";
    els.btnHudExpand.style.display = "block";
  };
  els.btnHudExpand.onclick = function () {
    hudCollapsed = false;
    els.hudTop.style.display = "flex";
    els.bottomDock.style.display = "flex";
    els.screenToolbar.style.display = "flex";
    els.btnHudExpand.style.display = "none";
  };

  els.btnToggleKeyboard.onclick = function () {
    els.kbdDrawer.style.display = els.kbdDrawer.style.display === "none" ? "flex" : "none";
  };
  els.btnDragMode.onclick = function () {
    dragMode = !dragMode;
    els.btnDragMode.classList.toggle("active", dragMode);
    els.btnDragMode.textContent = dragMode ? "✋ Kéo thả: BẬT" : "✋ Kéo thả: Tắt";
  };
  els.btnRightClickQuick.onclick = function () { sendWs({ type: "mouse_btn", button: "right", action: "click" }); };
  els.btnSwitchMonitor.onclick = function () {
    currentMonitor = (currentMonitor + 1) % Math.max(1, monitorCount);
    sendWs({ type: "stream_pref", monitorIndex: currentMonitor });
    toast("Đã chuyển sang màn hình #" + (currentMonitor + 1));
  };
  els.btnMobileFullscreen.onclick = function () {
    if (!document.fullscreenElement && document.documentElement.requestFullscreen) {
      document.documentElement.requestFullscreen();
      els.btnHudCollapse.onclick();
    } else {
      if (document.exitFullscreen) document.exitFullscreen();
      els.btnHudExpand.onclick();
    }
  };
  els.btnZoomCycle.onclick = function () {
    if (zoomScale < 1.5) zoomScale = 2.0;
    else if (zoomScale < 2.6) zoomScale = 3.0;
    else zoomScale = 1.0;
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
    focusWindow = !focusWindow;
    els.btnFocusWindow.classList.toggle("active", focusWindow);
    sendWs({ type: "stream_pref", focusWindow: focusWindow });
    toast(focusWindow ? "🪟 Chỉ chiếu cửa sổ đang mở trên PC!" : "🖥️ Chiếu toàn màn hình PC");
  };
  els.btnOnScreenTrackpad.onclick = function () {
    onScreenTrackpad = !onScreenTrackpad;
    els.btnOnScreenTrackpad.classList.toggle("active", onScreenTrackpad);
    toast(onScreenTrackpad ? "🖱️ Vuốt trên màn hình để rê chuột PC, chạm để click!" : "👆 Chế độ chạm trực tiếp");
  };

  els.btnSendText.onclick = function () {
    if (!els.remoteTextInput.value) return;
    sendWs({ type: "key_text", text: els.remoteTextInput.value });
    els.remoteTextInput.value = "";
  };
  els.btnTpSendText.onclick = function () {
    if (!els.tpTextInput.value) return;
    sendWs({ type: "key_text", text: els.tpTextInput.value });
    els.tpTextInput.value = "";
  };
  els.btnTpLeft.onclick = function () { sendWs({ type: "mouse_btn", button: "left", action: "click" }); };
  els.btnTpRight.onclick = function () { sendWs({ type: "mouse_btn", button: "right", action: "click" }); };

  document.querySelectorAll("[data-combo]").forEach(function (b) {
    b.onclick = function () { sendWs({ type: "key_combo", combo: b.getAttribute("data-combo") }); };
  });
  document.querySelectorAll("[data-macro]").forEach(function (b) {
    b.onclick = function () {
      sendWs({ type: "macro", action: b.getAttribute("data-macro") });
      if (navigator.vibrate) navigator.vibrate(15);
      toast("Đã thực thi!");
    };
  });

  els.btnCastScreen.onclick = function () { startCast("screen"); };
  els.btnCastCamBack.onclick = function () { startCast("back"); };
  els.btnCastCamFront.onclick = function () { startCast("front"); };
  els.btnCastStop.onclick = stopCast;

  els.mobileUploadInput.onchange = function () {
    var files = els.mobileUploadInput.files;
    if (!files || !files.length) return;
    els.uploadStatus.textContent = "Đang gửi " + files.length + " file...";
    var done = 0;
    Array.prototype.forEach.call(files, function (f) {
      fetch("/api/files/upload?bucket=received&name=" + encodeURIComponent(f.name) + "&pin=" + encodeURIComponent(pin), {
        method: "POST",
        body: f
      }).then(function () {
        done++;
        els.uploadStatus.textContent = "Đã gửi " + done + "/" + files.length + " file lên Laptop!";
        if (done === files.length) toast("Gửi file hoàn tất!");
      });
    });
  };

  els.btnMobilePushClip.onclick = function () {
    sendWs({ type: "clipboard_push", text: els.mobileClipText.value });
    toast("Đã gửi Clipboard lên Laptop!");
  };
  els.btnMobileCopyClip.onclick = function () {
    if (navigator.clipboard) navigator.clipboard.writeText(els.mobileClipText.value);
    toast("Đã copy vào điện thoại!");
  };

  function playPcAudioPacket(pkt) {
    if (!audioCtx) return;
    var sampleRate = pkt[1] | (pkt[2] << 8);
    var channels = pkt[3] || 2;
    var pcmBytes = pkt.subarray(5);
    var sampleCount = Math.floor(pcmBytes.length / 2);
    var frameCount = Math.floor(sampleCount / channels);
    if (frameCount <= 0 || !sampleRate) return;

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
      btn.innerHTML = (b.Icon || "⚡") + "<span>" + (b.Label || "") + "</span>";
      btn.onclick = function () {
        sendWs({ type: "deck_exec", id: b.Id });
        if (navigator.vibrate) navigator.vibrate(15);
        toast("✓ " + b.Label);
      };
      els.mDeckGrid.appendChild(btn);
    });
  }

  els.btnToggleAudio.onclick = function () {
    wantsAudio = !wantsAudio;
    if (wantsAudio) {
      var Ctx = window.AudioContext || window.webkitAudioContext;
      if (!audioCtx && Ctx) audioCtx = new Ctx();
      if (audioCtx && audioCtx.state === "suspended") audioCtx.resume();
      audioNextTime = 0;
    }
    els.btnToggleAudio.classList.toggle("active", wantsAudio);
    els.btnToggleAudio.textContent = wantsAudio ? "🔊 Loa PC: BẬT" : "🔊 Loa PC: Tắt";
    sendWs({ type: "audio_pref", wantsAudio: wantsAudio });
    toast(wantsAudio ? "Đang phát âm thanh từ Laptop ra Điện thoại!" : "Đã tắt âm thanh PC");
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

  // Drawing Tablet / Presentation Laser Pointer
  (function setupTablet() {
    var canvas = els.tabletCanvas;
    var drawing = false;
    var laserMode = false;
    var keepAwake = false;
    var lastPt = null;

    function ensureSize() {
      var rect = canvas.parentElement.getBoundingClientRect();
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
      ensureSize();
      if (e.touches.length !== 1) return;
      drawing = true;
      var p = mapToPc(e.touches[0].clientX, e.touches[0].clientY);
      lastPt = p;
      if (laserMode) {
        sendWs({ type: "laser_move", x: p.x, y: p.y, color: "red" });
      } else {
        sendWs({ type: "mouse_move", x: p.x, y: p.y });
        sendWs({ type: "mouse_btn", button: "left", action: "down" });
      }
    }, { passive: false });

    canvas.addEventListener("touchmove", function (e) {
      e.preventDefault();
      if (!drawing || e.touches.length !== 1) return;
      var p = mapToPc(e.touches[0].clientX, e.touches[0].clientY);
      var ctx = canvas.getContext("2d");
      if (lastPt) {
        ctx.strokeStyle = laserMode ? "#ff2d55" : "#00e5ff";
        ctx.lineWidth = laserMode ? 4 : 3;
        ctx.lineCap = "round";
        ctx.beginPath();
        ctx.moveTo(lastPt.lx, lastPt.ly);
        ctx.lineTo(p.lx, p.ly);
        ctx.stroke();
      }
      lastPt = p;
      if (laserMode) {
        sendWs({ type: "laser_move", x: p.x, y: p.y, color: "red" });
      } else {
        sendWs({ type: "mouse_move", x: p.x, y: p.y });
      }
    }, { passive: false });

    canvas.addEventListener("touchend", function (e) {
      e.preventDefault();
      if (drawing) {
        drawing = false;
        lastPt = null;
        if (laserMode) {
          sendWs({ type: "laser_hide" });
          canvas.getContext("2d").clearRect(0, 0, canvas.width, canvas.height);
        } else {
          sendWs({ type: "mouse_btn", button: "left", action: "up" });
        }
      }
    }, { passive: false });

    els.btnTabletLaserToggle.onclick = function () {
      laserMode = !laserMode;
      els.btnTabletLaserToggle.classList.toggle("active", laserMode);
      els.btnTabletLaserToggle.textContent = laserMode ? "🔴 Đèn Laser: BẬT" : "🔴 Đèn Laser: Tắt";
      els.tabletTitle.textContent = laserMode ? "Chiếu Laser Đỏ trực tiếp lên màn hình Laptop" : "Bảng vẽ & Ký tên lên Laptop";
      if (!laserMode) sendWs({ type: "laser_hide" });
    };
    els.btnKeepAwakeMob.onclick = function () {
      keepAwake = !keepAwake;
      els.btnKeepAwakeMob.classList.toggle("active", keepAwake);
      sendWs({ type: "keep_awake", enabled: keepAwake });
      toast(keepAwake ? "PC sẽ không tự tắt màn hình!" : "Đã tắt chế độ giữ sáng PC");
    };
    els.btnQuickOcr.onclick = function () {
      sendWs({ type: "ocr_quick" });
      toast("Đang quét chữ từ màn hình Laptop...");
    };
    els.btnTabletClear.onclick = function () {
      ensureSize();
      canvas.getContext("2d").clearRect(0, 0, canvas.width, canvas.height);
    };
    els.btnTabletZone.onclick = function () {
      tabletFullScreen = !tabletFullScreen;
      els.btnTabletZone.textContent = tabletFullScreen ? "📐 Vùng: Toàn MH" : "📐 Vùng: Giữa MH";
    };
    els.btnTabletClick.onclick = function () {
      sendWs({ type: "mouse_btn", button: "left", action: "click" });
    };
  })();

  // Wireless Gamepad + Gyroscope Steering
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
    stickBase.addEventListener("touchend", function (e) {
      e.preventDefault();
      stickKnob.style.transform = "translate(-50%, -50%)";
      stickKeys = [];
      syncKeys(0, 0);
    }, { passive: false });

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
    aimPad.addEventListener("touchend", function () { aimLast = null; });

    document.querySelectorAll("[data-gpkey]").forEach(function (el) {
      var key = el.getAttribute("data-gpkey");
      el.addEventListener("touchstart", function (e) {
        e.preventDefault();
        btnKeys[key] = true;
        syncKeys(0, 0);
      }, { passive: false });
      el.addEventListener("touchend", function (e) {
        e.preventDefault();
        btnKeys[key] = false;
        syncKeys(0, 0);
      }, { passive: false });
    });

    document.querySelectorAll("[data-gpmouse]").forEach(function (el) {
      var btn = el.getAttribute("data-gpmouse");
      el.addEventListener("touchstart", function (e) {
        e.preventDefault();
        sendWs({ type: "mouse_btn", button: btn, action: "down" });
      }, { passive: false });
      el.addEventListener("touchend", function (e) {
        e.preventDefault();
        sendWs({ type: "mouse_btn", button: btn, action: "up" });
      }, { passive: false });
    });

    document.querySelectorAll("[data-gpmode]").forEach(function (b) {
      b.onclick = function () {
        document.querySelectorAll("[data-gpmode]").forEach(function (x) { x.classList.remove("active"); });
        b.classList.add("active");
        gpMode = b.getAttribute("data-gpmode");
        stickKeys = [];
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

  function applyReadOnlyUi() {
    if (!isReadOnly) return;
    els.mStatusText.textContent = "👁️ Đang xem (Chỉ xem)";
    els.bottomDock.style.display = "none";
    ["btnVoiceCmd", "btnQuickOcr", "btnToggleKeyboard", "btnDragMode", "btnRightClickQuick", "btnSwitchMonitor", "btnOnScreenTrackpad", "btnFocusWindow"].forEach(function (id) {
      var el = document.getElementById(id);
      if (el) el.style.display = "none";
    });
  }

  // Voice-to-PC (Vietnamese Web Speech API)
  els.btnVoiceCmd.onclick = function () {
    var SR = window.SpeechRecognition || window.webkitSpeechRecognition;
    if (!SR) {
      toast("Trình duyệt này chưa hỗ trợ nhận diện giọng nói Web Speech API.");
      return;
    }
    var rec = new SR();
    rec.lang = "vi-VN";
    rec.interimResults = false;
    rec.maxAlternatives = 1;
    els.btnVoiceCmd.classList.add("active");
    els.btnVoiceCmd.textContent = "🎙️ Đang nghe...";
    rec.onresult = function (e) {
      var said = (e.results[0] && e.results[0][0] && e.results[0][0].transcript) ? e.results[0][0].transcript.trim() : "";
      var low = said.toLowerCase();
      if (!said) return;
      if (low.indexOf("chụp màn hình") >= 0) sendWs({ type: "macro", action: "screenshot" });
      else if (low.indexOf("tăng âm") >= 0) sendWs({ type: "macro", action: "vol_up" });
      else if (low.indexOf("giảm âm") >= 0) sendWs({ type: "macro", action: "vol_down" });
      else if (low.indexOf("tắt tiếng") >= 0) sendWs({ type: "macro", action: "vol_mute" });
      else if (low.indexOf("tạm dừng") >= 0 || low.indexOf("phát nhạc") >= 0) sendWs({ type: "macro", action: "play_pause" });
      else if (low.indexOf("khóa máy") >= 0) sendWs({ type: "macro", action: "lock" });
      else if (low.indexOf("mở youtube") >= 0) sendWs({ type: "handoff_open_url", url: "https://www.youtube.com" });
      else sendWs({ type: "key_text", text: said + " " });
      toast("🎙️ " + said);
    };
    rec.onerror = function (err) { toast("Lỗi mic: " + (err.error || "Không nghe được")); };
    rec.onend = function () {
      els.btnVoiceCmd.classList.remove("active");
      els.btnVoiceCmd.textContent = "🎙️ Nói";
    };
    rec.start();
  };

  // Handoff Photo -> Auto OCR on PC
  els.mobilePhotoOcrInput.onchange = function () {
    var f = els.mobilePhotoOcrInput.files && els.mobilePhotoOcrInput.files[0];
    if (!f) return;
    els.uploadStatus.textContent = "Đang gửi ảnh & chạy OCR trên Laptop...";
    fetch("/api/handoff/photo-ocr?name=" + encodeURIComponent(f.name) + "&pin=" + encodeURIComponent(pin), {
      method: "POST",
      body: f
    }).then(function (r) { return r.json(); }).then(function (res) {
      if (res.text) {
        els.mobileClipText.value = res.text;
        els.uploadStatus.textContent = "✓ Đã lưu " + res.saved + " & rút chữ vào Clipboard!";
        toast("🧠 Đã tách chữ từ ảnh!");
      } else {
        els.uploadStatus.textContent = "Đã lưu " + (res.saved || "ảnh") + " (không nhận diện được chữ).";
      }
    });
  };

  els.btnMobileOpenUrlOnPc.onclick = function () {
    var txt = (els.mobileClipText.value || "").trim();
    if (!/^https?:\/\//i.test(txt)) {
      toast("Hãy dán link http:// hoặc https:// vào ô trên trước!");
      return;
    }
    sendWs({ type: "handoff_open_url", url: txt });
    toast("🌐 Đã mở link trên trình duyệt Laptop!");
  };

  document.querySelectorAll("[data-mpwr]").forEach(function (b) {
    b.onclick = function () {
      var act = b.getAttribute("data-mpwr");
      var mins = Number(b.getAttribute("data-mmins") || 0);
      sendWs({ type: "power_timer", action: act, minutes: mins });
      toast(mins > 0 ? ("⏰ Hẹn giờ " + act + " sau " + mins + " phút") : ("Đã gửi lệnh " + act));
    };
  });
  els.btnMobileCancelPwr.onclick = function () {
    sendWs({ type: "power_timer", cancel: true });
    toast("Đã hủy hẹn giờ nguồn!");
  };

  verifyPinAndConnect(pin);
})();
