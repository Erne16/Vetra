// Web Audio'nun decodeAudioData() işlevi için AAC yedeği (MP4/M4A ve ham .aac dosyaları).
// Pakette AAC çözücü yoktur, AAC'yi Windows çözer; motor bu yolu decodeAudioData() içinde kullanamaz, WebCodecs içinde kullanır.
// Önce her zaman motorun kendi işlevi denenir. Yalnızca o başarısız olursa ve veri AAC ise burada çözülür.
(function () {
  try {
    if (!self.BaseAudioContext || !self.AudioDecoder || !self.OfflineAudioContext) return;
    var proto = BaseAudioContext.prototype, original = proto.decodeAudioData;
    if (!original) return;

    var isAdts = function (b, i) { return i + 7 <= b.length && b[i] === 0xFF && (b[i + 1] & 0xF6) === 0xF0; };
    var isMp4 = function (b) { return b.length > 12 && b[4] === 0x66 && b[5] === 0x74 && b[6] === 0x79 && b[7] === 0x70; };
    var afterId3 = function (b) {
      return b.length > 10 && b[0] === 0x49 && b[1] === 0x44 && b[2] === 0x33 ? 10 + ((b[6] & 127) << 21 | (b[7] & 127) << 14 | (b[8] & 127) << 7 | b[9] & 127) : 0;
    };
    var RATES = [96000, 88200, 64000, 48000, 44100, 32000, 24000, 22050, 16000, 12000, 11025, 8000, 7350];

    // Ham .aac: her parça zaten kendi başlığını taşır.
    function readAdts(b) {
      var i = afterId3(b), packets = [], rate = 0, channels = 0;
      while (isAdts(b, i)) {
        var size = (b[i + 3] & 3) << 11 | b[i + 4] << 3 | b[i + 5] >> 5;
        if (size < 7 || i + size > b.length) break;
        if (!rate) { rate = RATES[b[i + 2] >> 2 & 15]; channels = (b[i + 2] & 1) << 2 | b[i + 3] >> 6; }
        packets.push(b.subarray(i, i + size));
        i += size;
      }
      return { packets: packets, rate: rate, channels: channels === 7 ? 8 : channels || 2, start: 0, length: 0 };
    }

    // MP4: ilk ses izinin parçaları; her birinin önüne ADTS başlığı eklenir.
    function readMp4(b) {
      var v = new DataView(b.buffer, b.byteOffset, b.byteLength);
      var u32 = function (p) { return v.getUint32(p); };
      var u64 = function (p) { return u32(p) * 4294967296 + u32(p + 4); };
      function boxes(from, to) {
        var found = {}, p = from;
        while (p + 8 <= to) {
          var size = u32(p), name = String.fromCharCode(b[p + 4], b[p + 5], b[p + 6], b[p + 7]), head = 8;
          if (size === 1) { size = u64(p + 8); head = 16; } else if (size === 0) size = to - p;
          if (size < head || p + size > to) break;
          (found[name] = found[name] || []).push([p + head, p + size]);
          p += size;
        }
        return found;
      }
      var inside = function (box) { return boxes(box[0], box[1]); };
      var moov = inside(boxes(0, b.length).moov[0]), movieScale = u32(moov.mvhd[0][0] + (b[moov.mvhd[0][0]] === 1 ? 20 : 12));
      for (var t = 0; t < moov.trak.length; t++) {
        var trak = inside(moov.trak[t]), mdia = inside(trak.mdia[0]), h = mdia.hdlr[0][0];
        if (String.fromCharCode(b[h + 8], b[h + 9], b[h + 10], b[h + 11]) !== 'soun') continue;
        var md = mdia.mdhd[0][0], scale = u32(md + (b[md] === 1 ? 20 : 12)), stbl = inside(inside(mdia.minf[0]).stbl[0]);
        var entry = boxes(stbl.stsd[0][0] + 8, stbl.stsd[0][1]).mp4a[0];
        var esds = boxes(entry[0] + 28 + (v.getUint16(entry[0] + 8) === 1 ? 16 : 0), entry[1]).esds[0];

        // esds > ES (3) > DecoderConfig (4) > AudioSpecificConfig (5)
        var p = esds[0] + 4, asc = null;
        var tag = function () { var id = b[p++], n = 0, x; do { x = b[p++]; n = n << 7 | x & 127; } while (x & 128); return [id, n]; };
        while (p < esds[1] && !asc) {
          var d = tag();
          if (d[0] === 3) { var f = b[p + 2]; p += 3 + (f & 128 ? 2 : 0) + (f & 64 ? 1 + b[p + 3] : 0) + (f & 32 ? 2 : 0); }
          else if (d[0] === 4) p += 13;
          else if (d[0] === 5) asc = b.subarray(p, p + d[1]);
          else p += d[1];
        }
        var bit = 0, bits = function (n) { for (var r = 0; n--; bit++) r = r << 1 | asc[bit >> 3] >> 7 - (bit & 7) & 1; return r; };
        var type = bits(5), index = bits(4), channels = 0;
        if (index === 15) throw 0; // ADTS bu hızı yazamaz
        channels = bits(4);
        if (type === 5 || type === 29) { if (bits(4) === 15) bits(24); type = bits(5); }
        if (type < 1 || type > 4 || channels < 1 || channels > 7) throw 0;

        var sz = stbl.stsz[0][0], same = u32(sz + 4), count = u32(sz + 8), sc = stbl.stsc[0][0], runs = u32(sc + 4);
        var wide = !stbl.stco, co = (stbl.stco || stbl.co64)[0][0], chunks = u32(co + 4), packets = [], run = 0;
        for (var c = 0; c < chunks && packets.length < count; c++) {
          while (run + 1 < runs && u32(sc + 8 + (run + 1) * 12) <= c + 1) run++;
          var at = wide ? u64(co + 8 + c * 8) : u32(co + 8 + c * 4);
          for (var k = u32(sc + 12 + run * 12); k > 0 && packets.length < count; k--) {
            var n = same || u32(sz + 12 + packets.length * 4), full = n + 7, out = new Uint8Array(full);
            if (at + n > b.length || full > 8191) throw 0;
            out.set([0xFF, 0xF1, type - 1 << 6 | index << 2 | channels >> 2, (channels & 3) << 6 | full >> 11, full >> 3 & 255, (full & 7) << 5 | 31, 0xFC]);
            out.set(b.subarray(at, at + n), 7);
            packets.push(out);
            at += n;
          }
        }
        // Düzenleme listesi: kodlayıcının başa ve sona eklediği sessizlik atılır.
        var start = 0, length = 0, edit = trak.edts && inside(trak.edts[0]).elst;
        if (edit) {
          var e = edit[0][0], long = b[e] === 1;
          for (var q = 0, o = e + 8; q < u32(e + 4); q++, o += long ? 20 : 12) {
            var media = long ? v.getInt32(o + 8) * 4294967296 + u32(o + 12) : v.getInt32(o + 4);
            if (media < 0) continue;
            start = media / scale; length = (long ? u64(o) : u32(o)) / movieScale;
            break;
          }
        }
        return { packets: packets, rate: RATES[index], channels: channels === 7 ? 8 : channels, start: start, length: length };
      }
      throw 0;
    }

    function decode(bytes, context) {
      return new Promise(function (resolve, reject) {
        var track = isMp4(bytes) ? readMp4(bytes) : readAdts(bytes);
        if (!track.packets.length || !track.rate) throw 0;
        var parts = [], rate = 0, channels = 0, frames = 0;
        var decoder = new AudioDecoder({
          error: reject,
          output: function (data) {
            try {
              // HE-AAC'ta gerçek hız ve kanal sayısı ilk parçadan sonra kesinleşebilir; başta kalan kısa parça atılır.
              if (data.sampleRate !== rate || data.numberOfChannels !== channels) { parts = []; frames = 0; rate = data.sampleRate; channels = data.numberOfChannels; }
              var part = [];
              for (var c = 0; c < channels; c++) {
                part.push(new Float32Array(data.numberOfFrames));
                data.copyTo(part[c], { planeIndex: c, format: 'f32-planar' });
              }
              parts.push(part);
              frames += data.numberOfFrames;
            } finally { data.close(); }
          }
        });
        decoder.configure({ codec: 'mp4a.40.2', sampleRate: track.rate, numberOfChannels: track.channels });
        var step = 1024 / track.rate * 1e6;
        track.packets.forEach(function (packet, i) {
          decoder.decode(new EncodedAudioChunk({ type: 'key', timestamp: Math.round(i * step), duration: Math.round(step), data: packet }));
        });
        decoder.flush().then(function () {
          decoder.close();
          if (!frames) throw 0;
          var skip = Math.min(Math.round(track.start * rate), frames - 1), size = frames - skip;
          if (track.length > 0) size = Math.max(1, Math.min(size, Math.round(track.length * rate)));
          var buffer = new AudioBuffer({ length: size, numberOfChannels: channels, sampleRate: rate });
          for (var c = 0; c < channels; c++) {
            var target = buffer.getChannelData(c), at = -skip;
            for (var i = 0; i < parts.length && at < size; i++) {
              var from = Math.max(0, -at), to = Math.min(parts[i][c].length, size - at);
              if (to > from) target.set(parts[i][c].subarray(from, to), at + from);
              at += parts[i][c].length;
            }
          }
          if (rate === context.sampleRate) return buffer;
          var offline = new OfflineAudioContext(channels, Math.max(1, Math.round(size * context.sampleRate / rate)), context.sampleRate), source = offline.createBufferSource();
          source.buffer = buffer; source.connect(offline.destination); source.start();
          return offline.startRendering();
        }).then(resolve, reject);
      });
    }

    proto.decodeAudioData = new Proxy(original, {
      apply: function (target, context, args) {
        var copy = null;
        try {
          var bytes = new Uint8Array(args[0]); // motor asıl tamponu boşaltır; yedeğe yalnızca AAC olabilecek veri için kopya ayrılır
          if (args[0] instanceof ArrayBuffer && (isMp4(bytes) || isAdts(bytes, afterId3(bytes)))) copy = bytes.slice();
        } catch (e) {}
        if (!copy) return Reflect.apply(target, context, args);
        var done = args[1], failed = args[2];
        var result = Reflect.apply(target, context, [args[0]]).catch(function (error) {
          return decode(copy, context).catch(function () { throw error; });
        });
        result.then(typeof done === 'function' ? done : null, typeof failed === 'function' ? failed : function () {});
        return result;
      }
    });
  } catch (e) {}
})();
