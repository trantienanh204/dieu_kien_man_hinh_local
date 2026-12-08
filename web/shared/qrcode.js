/* Minimal pure-JS QR Code generator (Versions 1-10, Byte mode, ECC Level M) */
(function (global) {
  "use strict";

  var EXP = new Array(256);
  var LOG = new Array(256);
  (function initGF() {
    var x = 1;
    for (var i = 0; i < 255; i++) {
      EXP[i] = x;
      LOG[x] = i;
      x <<= 1;
      if (x & 0x100) x ^= 0x11d;
    }
    for (var j = 255; j < 256; j++) EXP[j] = EXP[j - 255];
  })();

  function gfMul(a, b) {
    if (a === 0 || b === 0) return 0;
    return EXP[(LOG[a] + LOG[b]) % 255];
  }

  function rsGeneratorPoly(ecCount) {
    var poly = [1];
    for (var i = 0; i < ecCount; i++) {
      var next = new Array(poly.length + 1).fill(0);
      var factor = EXP[i];
      for (var j = 0; j < poly.length; j++) {
        next[j] ^= poly[j];
        next[j + 1] ^= gfMul(poly[j], factor);
      }
      poly = next;
    }
    return poly;
  }

  function rsEncode(data, ecCount) {
    var gen = rsGeneratorPoly(ecCount);
    var res = data.slice();
    for (var k = 0; k < ecCount; k++) res.push(0);
    for (var i = 0; i < data.length; i++) {
      var coef = res[i];
      if (coef !== 0) {
        for (var j = 0; j < gen.length; j++) {
          res[i + j] ^= gfMul(gen[j], coef);
        }
      }
    }
    return res.slice(data.length);
  }

  // Version 1..10 EC Level M: [totalDataBytes, ecPerBlock, g1Blocks, g1Data, g2Blocks, g2Data, alignCenters]
  var VERSIONS_M = {
    1:  [16,  10, 1, 16, 0, 0, []],
    2:  [28,  16, 1, 28, 0, 0, [6, 18]],
    3:  [44,  26, 1, 44, 0, 0, [6, 22]],
    4:  [64,  18, 2, 32, 0, 0, [6, 26]],
    5:  [86,  24, 2, 43, 0, 0, [6, 30]],
    6:  [108, 16, 4, 27, 0, 0, [6, 34]],
    7:  [124, 18, 4, 31, 0, 0, [6, 22, 38]],
    8:  [154, 22, 2, 38, 2, 39, [6, 24, 42]],
    9:  [182, 22, 3, 36, 2, 37, [6, 26, 46]],
    10: [216, 26, 4, 43, 1, 44, [6, 28, 50]]
  };

  function utf8Bytes(str) {
    if (typeof TextEncoder !== "undefined") {
      return Array.prototype.slice.call(new TextEncoder().encode(str));
    }
    var out = [];
    for (var i = 0; i < str.length; i++) {
      var c = str.charCodeAt(i);
      if (c < 128) out.push(c);
      else if (c < 2048) out.push(192 | (c >> 6), 128 | (c & 63));
      else out.push(224 | (c >> 12), 128 | ((c >> 6) & 63), 128 | (c & 63));
    }
    return out;
  }

  function pickVersion(byteLen) {
    for (var v = 1; v <= 10; v++) {
      var countBits = v < 10 ? 8 : 16;
      var headerBits = 4 + countBits;
      var capBytes = VERSIONS_M[v][0];
      if (headerBits + byteLen * 8 <= capBytes * 8) return v;
    }
    return 10;
  }

  function buildCodewords(bytes, ver) {
    var spec = VERSIONS_M[ver];
    var capBytes = spec[0];
    var ecPerBlock = spec[1];
    var g1Blocks = spec[2];
    var g1Data = spec[3];
    var g2Blocks = spec[4];
    var g2Data = spec[5];

    var bits = [];
    function pushBits(val, len) {
      for (var i = len - 1; i >= 0; i--) bits.push((val >> i) & 1);
    }

    pushBits(4, 4); // Byte mode
    pushBits(bytes.length, ver < 10 ? 8 : 16);
    for (var i = 0; i < bytes.length; i++) pushBits(bytes[i], 8);

    var capBits = capBytes * 8;
    var term = Math.min(4, capBits - bits.length);
    pushBits(0, term);
    while (bits.length % 8 !== 0) bits.push(0);

    var data = [];
    for (var b = 0; b < bits.length; b += 8) {
      var byteVal = 0;
      for (var k = 0; k < 8; k++) byteVal = (byteVal << 1) | bits[b + k];
      data.push(byteVal);
    }
    var padIdx = 0;
    while (data.length < capBytes) {
      data.push(padIdx % 2 === 0 ? 0xec : 0x11);
      padIdx++;
    }

    var blocks = [];
    var ecBlocks = [];
    var offset = 0;
    for (var b1 = 0; b1 < g1Blocks; b1++) {
      var slice1 = data.slice(offset, offset + g1Data);
      offset += g1Data;
      blocks.push(slice1);
      ecBlocks.push(rsEncode(slice1, ecPerBlock));
    }
    for (var b2 = 0; b2 < g2Blocks; b2++) {
      var slice2 = data.slice(offset, offset + g2Data);
      offset += g2Data;
      blocks.push(slice2);
      ecBlocks.push(rsEncode(slice2, ecPerBlock));
    }

    var result = [];
    var maxDataLen = Math.max(g1Data, g2Data);
    for (var idx = 0; idx < maxDataLen; idx++) {
      for (var bi = 0; bi < blocks.length; bi++) {
        if (idx < blocks[bi].length) result.push(blocks[bi][idx]);
      }
    }
    for (var ei = 0; ei < ecPerBlock; ei++) {
      for (var ej = 0; ej < ecBlocks.length; ej++) {
        result.push(ecBlocks[ej][ei]);
      }
    }
    return result;
  }

  function createMatrix(ver) {
    var size = ver * 4 + 17;
    var modules = [];
    var isFunc = [];
    for (var r = 0; r < size; r++) {
      modules.push(new Array(size).fill(false));
      isFunc.push(new Array(size).fill(false));
    }

    function setFunc(r, c, val) {
      if (r < 0 || r >= size || c < 0 || c >= size) return;
      modules[r][c] = !!val;
      isFunc[r][c] = true;
    }

    function drawFinder(top, left) {
      for (var dr = -1; dr <= 7; dr++) {
        for (var dc = -1; dc <= 7; dc++) {
          var rr = top + dr;
          var cc = left + dc;
          if (rr < 0 || rr >= size || cc < 0 || cc >= size) continue;
          var on =
            (dr >= 0 && dr <= 6 && (dc === 0 || dc === 6)) ||
            (dc >= 0 && dc <= 6 && (dr === 0 || dr === 6)) ||
            (dr >= 2 && dr <= 4 && dc >= 2 && dc <= 4);
          setFunc(rr, cc, on);
        }
      }
    }

    drawFinder(0, 0);
    drawFinder(0, size - 7);
    drawFinder(size - 7, 0);

    for (var i = 8; i < size - 8; i++) {
      setFunc(6, i, i % 2 === 0);
      setFunc(i, 6, i % 2 === 0);
    }

    var aligns = VERSIONS_M[ver][6];
    for (var ai = 0; ai < aligns.length; ai++) {
      for (var aj = 0; aj < aligns.length; aj++) {
        var ar = aligns[ai];
        var ac = aligns[aj];
        if ((ar === 6 && ac === 6) || (ar === 6 && ac === size - 7) || (ar === size - 7 && ac === 6)) continue;
        for (var dr2 = -2; dr2 <= 2; dr2++) {
          for (var dc2 = -2; dc2 <= 2; dc2++) {
            var dist = Math.max(Math.abs(dr2), Math.abs(dc2));
            setFunc(ar + dr2, ac + dc2, dist !== 1);
          }
        }
      }
    }

    // Reserve format info + dark module
    for (var k = 0; k < 9; k++) {
      if (k !== 6) {
        setFunc(8, k, false);
        setFunc(k, 8, false);
      }
    }
    for (var m = 0; m < 8; m++) {
      setFunc(8, size - 1 - m, false);
      setFunc(size - 1 - m, 8, false);
    }
    setFunc(size - 8, 8, true);

    // Reserve version info for ver >= 7
    if (ver >= 7) {
      for (var vi = 0; vi < 6; vi++) {
        for (var vj = 0; vj < 3; vj++) {
          setFunc(vi, size - 11 + vj, false);
          setFunc(size - 11 + vj, vi, false);
        }
      }
    }

    return { size: size, modules: modules, isFunc: isFunc, setFunc: setFunc };
  }

  function placeData(mat, codewords) {
    var size = mat.size;
    var bitIdx = 0;
    var totalBits = codewords.length * 8;
    var up = true;
    for (var right = size - 1; right >= 1; right -= 2) {
      if (right === 6) right = 5;
      for (var vert = 0; vert < size; vert++) {
        var r = up ? size - 1 - vert : vert;
        for (var j = 0; j < 2; j++) {
          var c = right - j;
          if (!mat.isFunc[r][c]) {
            var dark = false;
            if (bitIdx < totalBits) {
              dark = ((codewords[bitIdx >> 3] >> (7 - (bitIdx & 7))) & 1) !== 0;
              bitIdx++;
            }
            mat.modules[r][c] = dark;
          }
        }
      }
      up = !up;
    }
  }

  function applyMask(mat, mask) {
    var size = mat.size;
    for (var r = 0; r < size; r++) {
      for (var c = 0; c < size; c++) {
        if (mat.isFunc[r][c]) continue;
        var inv = false;
        switch (mask) {
          case 0: inv = (r + c) % 2 === 0; break;
          case 1: inv = r % 2 === 0; break;
          case 2: inv = c % 3 === 0; break;
          case 3: inv = (r + c) % 3 === 0; break;
          case 4: inv = (Math.floor(r / 2) + Math.floor(c / 3)) % 2 === 0; break;
          case 5: inv = ((r * c) % 2) + ((r * c) % 3) === 0; break;
          case 6: inv = (((r * c) % 2) + ((r * c) % 3)) % 2 === 0; break;
          case 7: inv = (((r + c) % 2) + ((r * c) % 3)) % 2 === 0; break;
        }
        if (inv) mat.modules[r][c] = !mat.modules[r][c];
      }
    }
  }

  function drawFormatBits(mat, mask) {
    // EC Level M = 00
    var data = (0 << 3) | mask;
    var rem = data;
    for (var i = 0; i < 10; i++) rem = (rem << 1) ^ ((rem >> 9) * 0x537);
    var bits = ((data << 10) | rem) ^ 0x5412;
    var size = mat.size;
    for (var k = 0; k < 15; k++) {
      var val = ((bits >> k) & 1) !== 0;
      // Copy 1 (top-left finder: down col 8 from row 0..8, then left row 8 from col 7..0)
      if (k < 6) mat.modules[k][8] = val;
      else if (k === 6) mat.modules[7][8] = val;
      else if (k === 7) mat.modules[8][8] = val;
      else if (k === 8) mat.modules[8][7] = val;
      else mat.modules[8][14 - k] = val;

      // Copy 2 (top-right row 8 col size-1..size-8; bottom-left col 8 row size-7..size-1)
      if (k < 8) mat.modules[8][size - 1 - k] = val;
      else mat.modules[size - 15 + k][8] = val;
    }
    mat.modules[size - 8][8] = true;
  }

  function drawVersionBits(mat, ver) {
    if (ver < 7) return;
    var rem = ver;
    for (var i = 0; i < 12; i++) rem = (rem << 1) ^ ((rem >> 11) * 0x1f25);
    var bits = (ver << 12) | rem;
    var size = mat.size;
    for (var k = 0; k < 18; k++) {
      var val = ((bits >> k) & 1) !== 0;
      var a = size - 11 + (k % 3);
      var b = Math.floor(k / 3);
      mat.modules[b][a] = val;
      mat.modules[a][b] = val;
    }
  }

  function penaltyScore(mat) {
    var size = mat.size;
    var score = 0;
    var darkCount = 0;
    for (var r = 0; r < size; r++) {
      var runColor = mat.modules[r][0];
      var runLen = 1;
      if (runColor) darkCount++;
      for (var c = 1; c < size; c++) {
        var v = mat.modules[r][c];
        if (v) darkCount++;
        if (v === runColor) {
          runLen++;
          if (runLen === 5) score += 3;
          else if (runLen > 5) score += 1;
        } else {
          runColor = v;
          runLen = 1;
        }
      }
    }
    for (var c2 = 0; c2 < size; c2++) {
      var runColor2 = mat.modules[0][c2];
      var runLen2 = 1;
      for (var r2 = 1; r2 < size; r2++) {
        if (mat.modules[r2][c2] === runColor2) {
          runLen2++;
          if (runLen2 === 5) score += 3;
          else if (runLen2 > 5) score += 1;
        } else {
          runColor2 = mat.modules[r2][c2];
          runLen2 = 1;
        }
      }
    }
    for (var r3 = 0; r3 < size - 1; r3++) {
      for (var c3 = 0; c3 < size - 1; c3++) {
        var b = mat.modules[r3][c3];
        if (b === mat.modules[r3][c3 + 1] && b === mat.modules[r3 + 1][c3] && b === mat.modules[r3 + 1][c3 + 1]) {
          score += 3;
        }
      }
    }
    var ratio = Math.abs((darkCount * 100) / (size * size) - 50);
    score += Math.floor(ratio / 5) * 10;
    return score;
  }

  function generateQrMatrix(text) {
    var bytes = utf8Bytes(text || "");
    var ver = pickVersion(bytes.length);
    var codewords = buildCodewords(bytes, ver);

    var bestMask = 0;
    var bestScore = Infinity;
    var bestMat = null;

    for (var mask = 0; mask < 8; mask++) {
      var mat = createMatrix(ver);
      placeData(mat, codewords);
      applyMask(mat, mask);
      drawFormatBits(mat, mask);
      drawVersionBits(mat, ver);
      var sc = penaltyScore(mat);
      if (sc < bestScore) {
        bestScore = sc;
        bestMask = mask;
        bestMat = mat;
      }
    }
    return bestMat;
  }

  function renderQrSvg(text, sizePx) {
    var mat = generateQrMatrix(text);
    var n = mat.size;
    var quiet = 4;
    var total = n + quiet * 2;
    var px = sizePx || 220;
    var paths = [];
    for (var r = 0; r < n; r++) {
      var c = 0;
      while (c < n) {
        if (!mat.modules[r][c]) {
          c++;
          continue;
        }
        var run = 1;
        while (c + run < n && mat.modules[r][c + run]) run++;
        paths.push("M" + (c + quiet) + "," + (r + quiet) + "h" + run + "v1h-" + run + "z");
        c += run;
      }
    }
    return (
      '<svg xmlns="http://www.w3.org/2000/svg" viewBox="0 0 ' +
      total +
      " " +
      total +
      '" width="' +
      px +
      '" height="' +
      px +
      '" shape-rendering="crispEdges">' +
      '<rect width="100%" height="100%" fill="#ffffff"/>' +
      '<path d="' +
      paths.join("") +
      '" fill="#000000"/>' +
      "</svg>"
    );
  }

  function renderQrDataUrl(text, targetPx) {
    var mat = generateQrMatrix(text);
    var n = mat.size;
    var quiet = 4;
    var total = n + quiet * 2;
    var desired = targetPx || 240;
    var modPx = Math.max(4, Math.round(desired / total));
    var px = total * modPx;
    if (typeof document !== "undefined") {
      var canvas = document.createElement("canvas");
      canvas.width = px;
      canvas.height = px;
      var ctx = canvas.getContext("2d");
      if (ctx) {
        ctx.fillStyle = "#ffffff";
        ctx.fillRect(0, 0, px, px);
        ctx.fillStyle = "#000000";
        for (var r = 0; r < n; r++) {
          var c = 0;
          while (c < n) {
            if (!mat.modules[r][c]) {
              c++;
              continue;
            }
            var run = 1;
            while (c + run < n && mat.modules[r][c + run]) run++;
            ctx.fillRect((c + quiet) * modPx, (r + quiet) * modPx, run * modPx, modPx);
            c += run;
          }
        }
        return { dataUrl: canvas.toDataURL("image/png"), px: px };
      }
    }
    return null;
  }

  function renderQrInto(container, text, targetPx) {
    if (!container) return;
    var res = renderQrDataUrl(text, targetPx);
    if (res && res.dataUrl) {
      container.innerHTML = "";
      var img = document.createElement("img");
      img.src = res.dataUrl;
      img.alt = "QR Pairing Code";
      img.className = "qr-img";
      img.width = res.px;
      img.height = res.px;
      container.appendChild(img);
      return;
    }
    container.innerHTML = renderQrSvg(text, targetPx || 220);
  }

  global.NexQR = {
    generateMatrix: generateQrMatrix,
    renderSvg: renderQrSvg,
    renderDataUrl: renderQrDataUrl,
    renderInto: renderQrInto
  };
})(window);
