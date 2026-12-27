// 표면 그림 보관함. 화면에 필요해진 것만 읽고, 지도가 없거나 읽지 못하면 절차적 무늬로 대신한다.
// 그래픽 API를 모른다. 올리고 지우는 일은 주입받은 함수가 한다.

/**
 * @param io {
 *   load(file, onLoad(image), onError)   지도 읽기
 *   generate(fallback) → 그림            무늬 만들기(느리므로 한 프레임에 하나만)
 *   upload(image) → {handle, bytes}
 *   release(image)                       올린 뒤(또는 쓸모없어진 뒤) 풀어 둔 픽셀을 버린다
 *   remove(handle)
 *   changed()                            새 그림이 준비됨 → 다시 그리기
 * }
 * @param budgetBytes 넘으면 오래 쓰지 않은 것부터 지운다
 */
export function createTextureLibrary(io, budgetBytes) {
  const entries = new Map(); // key → {state: 'loading' | 'queued' | 'ready', handle, bytes, used, source}
  const queue = [];
  const loaded = new Set(), failed = new Set(); // 파일 이름
  let frame = 0, bytes = 0, epoch = 0;

  /** 상한을 넘은 만큼 오래된 것부터 지운다. 마지막으로 그린 화면에 쓰인 것은 넘더라도 남긴다. */
  function evict() {
    while (bytes > budgetBytes) {
      let oldest = null;
      for (const [key, entry] of entries)
        if (entry.state === 'ready' && entry.used < frame - 1 && (!oldest || entry.used < oldest.entry.used)) oldest = { key, entry };
      if (!oldest) return;
      io.remove(oldest.entry.handle);
      bytes -= oldest.entry.bytes;
      entries.delete(oldest.key);
    }
  }

  function store(entry, image, source) {
    const { handle, bytes: size } = io.upload(image);
    io.release(image);
    Object.assign(entry, { state: 'ready', handle, bytes: size, source });
    bytes += size;
  }

  function enqueue(key, entry, fallback) {
    entry.state = 'queued';
    queue.push({ key, entry, fallback });
    io.changed();
  }

  return {
    /** 프레임을 그리기 전에 한 번. 자리를 비우고, 밀린 무늬를 하나만 만든다. */
    beginFrame() {
      frame++;
      evict();
      const next = queue.shift();
      if (!next) return;
      if (entries.get(next.key) === next.entry) store(next.entry, io.generate(next.fallback), 'procedural');
      if (queue.length > 0) io.changed();
    },

    /**
     * @param spec {file, fallback}. file이 null이면 처음부터 무늬를 쓴다. fallback이 null이면 실패해도 대신할 것이 없다.
     * @returns 준비된 그림의 handle. 아직이면 null
     */
    get(key, spec) {
      let entry = entries.get(key);
      if (!entry) {
        entry = { state: 'loading', handle: null, bytes: 0, used: frame, source: null };
        entries.set(key, entry);
        const started = epoch;
        if (spec.file === null || failed.has(spec.file)) {
          if (spec.fallback) enqueue(key, entry, spec.fallback);
        } else {
          io.load(spec.file, image => {
            if (started !== epoch) { // 그 사이 컨텍스트가 바뀌었다
              io.release(image);
              return;
            }
            loaded.add(spec.file);
            store(entry, image, 'map');
            io.changed();
          }, () => {
            if (started !== epoch) return;
            failed.add(spec.file);
            if (spec.fallback) enqueue(key, entry, spec.fallback);
          });
        }
      }
      entry.used = frame;
      return entry.handle;
    },

    /** 컨텍스트를 잃었을 때. handle은 이미 무효라 지우지 않는다. */
    reset() {
      entries.clear();
      queue.length = 0;
      bytes = 0;
      epoch++;
    },

    stats() {
      const ready = [...entries.values()].filter(e => e.state === 'ready');
      return {
        maps: ready.filter(e => e.source === 'map').length, procedural: ready.filter(e => e.source === 'procedural').length,
        pending: [...entries.values()].filter(e => e.state !== 'ready' && !(e.state === 'loading' && e.used < frame - 600)).length, loaded: loaded.size, failed: [...failed], bytes,
      };
    },
  };
}
