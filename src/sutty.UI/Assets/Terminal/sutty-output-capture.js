(function (root, factory) {
  'use strict';
  if (typeof module === 'object' && module.exports) {
    module.exports = factory();
  } else {
    root.SuttyOutputCapture = factory();
  }
}(typeof window === 'object' ? window : globalThis, function () {
  'use strict';

  // Reads rendered cells only, for the copy-screen button and explicit session recording.
  class OutputCapture {
    static *copyChunks(text, size = 256 * 1024) {
      size = Math.max(2, size);
      for (let offset = 0; offset < text.length;) {
        let end = Math.min(text.length, offset + size);
        const last = text.charCodeAt(end - 1);
        const next = text.charCodeAt(end);
        // A lone UTF-16 surrogate is invalid in System.Text.Json. Keep the pair
        // within one bridge message, including an emoji exactly on the boundary.
        if (last >= 0xd800 && last <= 0xdbff && next >= 0xdc00 && next <= 0xdfff) end -= 1;
        yield text.slice(offset, end);
        offset = end;
      }
    }

    constructor(terminal) {
      this.terminal = terminal;
      terminal.onLineFeed(() => this.lineFeed());
      terminal.onScroll(() => this.archiveScrolledLines());
    }

    startRecording() {
      if (this.recording || this.terminal.buffer.active.type !== 'normal') return false;
      this.recording = { parts: [], length: 0, column: this.position().column,
        marker: this.terminal.registerMarker(0) };
      return true;
    }

    // Read rendered cells only. xterm consumes control sequences before this point.
    // Flush one physical row at a time so a long wrapped line stays bounded too.
    flushRecording(endLine, endColumn, finish = false) {
      const record = this.recording;
      if (!record || this.terminal.buffer.active.type !== 'normal') return;
      const buffer = this.terminal.buffer.normal;
      // Clearing the screen disposes the marker with its row. Go on from the current row then.
      const lost = record.marker.isDisposed;
      if (lost) record.column = 0;
      const first = lost ? endLine : record.marker.line;
      if (first < 0 || first > endLine) return;
      for (let row = first; row <= endLine; row++) {
        const line = buffer.getLine(row);
        if (!line) break;
        let value = this.lineText(row, row === first ? record.column : 0,
          row === endLine ? endColumn : line.length);
        if (!(finish && row === endLine) && !buffer.getLine(row + 1)?.isWrapped) value += '\r\n';
        const remaining = 1024 * 1024 - record.length;
        if (value.length >= remaining) {
          let tail = value.slice(0, remaining);
          if (/[\uD800-\uDBFF]$/.test(tail)) tail = tail.slice(0, -1);
          record.parts.push(tail);
          this.stopRecording(false);
          this.onRecordingFull?.();
          return;
        }
        if (value) record.parts.push(value);
        record.length += value.length;
      }
      record.marker.dispose();
      if (finish) return;
      const position = this.position();
      record.marker = this.terminal.registerMarker(endLine + 1 - position.line);
      record.column = 0;
    }

    stopRecording(flush = true) {
      if (flush && this.recording) {
        const end = this.position();
        this.flushRecording(end.line, end.column, true);
      }
      if (this.recording) {
        this.recordedText = this.recording.parts.join('');
        this.recording.marker?.dispose();
        this.recording = null;
      }
      return this.recordedText || '';
    }

    discardRecording() {
      this.recording?.marker?.dispose();
      this.recording = null;
      this.recordedText = '';
    }

    position() {
      const buffer = this.terminal.buffer.active;
      return { line: buffer.baseY + buffer.cursorY, column: buffer.cursorX };
    }

    // Unlike translateToString(true), this preserves spaces explicitly written by
    // the application. Unwritten terminal padding has empty getChars(), not ' '.
    lineText(lineIndex, startColumn, endColumn) {
      const line = this.terminal.buffer.normal.getLine(lineIndex);
      if (!line) return '';
      const limit = Math.min(endColumn, line.length);
      let lastWritten = startColumn;
      for (let column = startColumn; column < limit; column += 1) {
        const cell = line.getCell(column);
        if (cell && cell.getChars() !== '') lastWritten = column + cell.getWidth();
      }
      return line.translateToString(false, startColumn, Math.min(lastWritten, limit));
    }

    lineFeed() {
      if (this.recording) this.flushRecording(this.position().line - 1, this.terminal.cols);
    }

    archiveScrolledLines() {
      if (this.recording) this.flushRecording(this.terminal.buffer.normal.baseY - 1, this.terminal.cols);
    }

    // Exactly the rows on show, in either buffer and at the current scroll position.
    // Invisible trailing blanks are dropped, so the same screen always gives the same
    // text however it was drawn. Empty when the screen shows nothing.
    visibleText() {
      const buffer = this.terminal.buffer.active;
      const rows = [];
      for (let row = 0; row < this.terminal.rows; row += 1) {
        const line = buffer.getLine(buffer.viewportY + row);
        let text = '';
        for (let column = 0; line && column < line.length; column++) {
          const cell = line.getCell(column);
          const width = cell.getWidth();
          if (!width) continue; // Continuation of a wide glyph.
          text += cell.isInvisible() ? ' '.repeat(width) : cell.getChars() || ' ';
        }
        rows.push(text.trimEnd());
      }
      while (rows.length && !rows[rows.length - 1]) rows.pop();
      return rows.join('\r\n');
    }
  }

  return OutputCapture;
}));
