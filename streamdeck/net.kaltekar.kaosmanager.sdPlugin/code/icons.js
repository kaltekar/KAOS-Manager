'use strict';
// Key images, drawn as SVG: a glyph, initials or a character portrait on the app's dark background, with an
// accent frame when the key is lit. Used by the plugin (as data URIs for setImage) and by the property
// inspector (inline SVG for the glyph picker), so it is plain script that works in both.
//
// Only simple SVG is used (paths, shapes, text, a linear gradient, an embedded image): no filters, masks or
// clip paths, so any SVG renderer draws it the same.

(function (root) {
  const BG = '#0b111e';
  const EDGE = '#312e59';

  /** The colors a profile key can have; the first is the app's accent. */
  const COLORS = {
    violet: '#8b5cf6',
    cyan: '#58c4dc',
    blue: '#5a8dee',
    purple: '#a67ce0',
    red: '#e05555',
    amber: '#e29234',
    gold: '#e0c050',
    green: '#5cc46a',
    white: '#e8e8e8',
  };

  const round = (v) => Math.round(v * 10) / 10;

  // Symbols are Tabler icons (tabler.js), loaded with require in the plugin and as a script in the inspector
  const Tabler = typeof module !== 'undefined' && module.exports ? require('./tabler') : root.Tabler;

  /** The symbols offered for profile keys, in picker order. */
  const PROFILE_GLYPHS = Tabler.PROFILE;

  // Symbols picked before the Tabler set, as their nearest Tabler icon
  const RENAMED = { mining: 'pick', cyno: 'flame', market: 'building-store', scout: 'eye', fleet: 'users-group' };

  // A small chevron in the top right corner, for a group's direction
  const chevron = (back) =>
    `<path d="${back ? 'M126 12L114 24L126 36' : 'M114 12L126 24L114 36'}" fill="none" stroke="#ffffff" stroke-width="6" stroke-linecap="round" stroke-linejoin="round"/>`;

  /** Halfway to the background: how a glyph looks on a key that isn't lit. */
  function dimmed(color) {
    const mix = (i) => Math.round((parseInt(color.substr(i, 2), 16) + parseInt(BG.substr(i, 2), 16)) / 2).toString(16).padStart(2, '0');
    return '#' + mix(1) + mix(3) + mix(5);
  }

  function frame(lit, color) {
    return lit
      ? `<rect x="4" y="4" width="136" height="136" rx="20" fill="none" stroke="${color}" stroke-width="7"/>`
      : `<rect x="2.5" y="2.5" width="139" height="139" rx="21" fill="none" stroke="${EDGE}" stroke-width="3"/>`;
  }

  function svg(body, size = 144) {
    return `<svg xmlns="http://www.w3.org/2000/svg" xmlns:xlink="http://www.w3.org/1999/xlink" width="${size}" height="${size}" viewBox="0 0 144 144">${body}</svg>`;
  }

  const uri = (markup) => 'data:image/svg+xml;charset=utf8,' + encodeURIComponent(markup);

  /** A symbol by action name (suspend, groupBack…) or Tabler icon name, 72 px across above the title. */
  function glyphBody(name, color) {
    const own = (table, key) => (Object.hasOwn(table, key) ? table[key] : undefined);
    const icon = own(Tabler.ACTIONS, name) || own(RENAMED, name) || name;
    const elements = own(Tabler.ICONS, icon) || Tabler.ICONS.crosshair;
    const extra = name === 'groupForward' || name === 'groupBack' ? chevron(name === 'groupBack') : '';
    return `<g transform="translate(36 18) scale(3)" fill="none" stroke="${color}" stroke-width="2" stroke-linecap="round" stroke-linejoin="round">${elements}</g>${extra}`;
  }

  /**
   * lit: true draws the accent frame, false dims the glyph (an indicator that is off), null is a key
   * without an indicator.
   */
  function glyphKey(name, color, lit) {
    const c = color || COLORS.violet;
    return uri(svg(`<rect width="144" height="144" fill="${BG}"/>${glyphBody(name, lit === false ? dimmed(c) : c)}${frame(lit === true, c)}`));
  }

  /** Just the glyph, for the picker. */
  function glyphSvg(name, color, size) {
    return svg(`<rect width="144" height="144" rx="18" fill="${BG}"/>${glyphBody(name, color || COLORS.violet)}`, size);
  }

  function escapeXml(text) {
    return String(text).replace(/[<>&"']/g, (ch) => ({ '<': '&lt;', '>': '&gt;', '&': '&amp;', '"': '&quot;', "'": '&apos;' })[ch]);
  }

  /** Up to four characters from a name: initials of words, numbers whole ("Min - Mining 5" → "MM5", "PVP" → "PVP"). */
  function initialsOf(name) {
    const parts = String(name || '').split(/[\s\-_]+/).filter(Boolean);
    // A short single word stays whole ("PVP")
    if (parts.length === 1 && parts[0].length <= 4) return parts[0].toUpperCase();
    const text = parts.map((p) => (/^\d+$/.test(p) ? p : p[0].toUpperCase())).join('');
    return text.slice(0, 4) || '?';
  }

  function initialsBody(text, color) {
    const t = String(text || '?').slice(0, 4);
    const size = t.length <= 2 ? 58 : t.length === 3 ? 46 : 36;
    return `<text x="72" y="${round(57 + size * 0.36)}" text-anchor="middle" font-family="Bahnschrift, Segoe UI, Arial" font-weight="bold" font-size="${size}" fill="${color}">${escapeXml(t)}</text>`;
  }

  function initialsKey(text, color, lit) {
    const c = color || COLORS.violet;
    return uri(svg(`<rect width="144" height="144" fill="${BG}"/>${initialsBody(text, lit === false ? dimmed(c) : c)}${frame(lit === true, c)}`));
  }

  /**
   * The whole portrait, above the title: EVE portraits are framed differently from character to character,
   * so it's shown uncropped rather than shifted.
   */
  function portraitBody(imageUri, dim) {
    const x = 28, y = 10, size = 88;
    return (
      `<image x="${x}" y="${y}" width="${size}" height="${size}" xlink:href="${imageUri}"/>` +
      (dim ? `<rect x="${x}" y="${y}" width="${size}" height="${size}" fill="${BG}" fill-opacity="0.6"/>` : '') +
      `<rect x="${x - 1}" y="${y - 1}" width="${size + 2}" height="${size + 2}" rx="3" fill="none" stroke="${EDGE}" stroke-width="2"/>`
    );
  }

  /** A portrait (an image data URI) above the title; dim when off. */
  function portraitKey(imageUri, color, lit) {
    const c = color || COLORS.violet;
    return uri(svg(`<rect width="144" height="144" fill="${BG}"/>${portraitBody(imageUri, lit === false)}${frame(lit === true, c)}`));
  }

  /** The app's mark, its tiles 70 px wide at the top of the key: eight window tiles round a larger lit one. */
  function markBody(lit, dim) {
    const k = 96 / 256;
    const at = (v) => round(v * k);
    const tile = (x, y, w, r) => `<rect x="${round(24 + x * k)}" y="${round(y * k)}" width="${at(w)}" height="${at(w)}" rx="${at(r)}"/>`;
    const outer = [34, 100, 166].flatMap((y) => [34, 100, 166].filter((x) => x !== 100 || y !== 100).map((x) => tile(x, y, 56, 10)));
    return (
      `<g fill="#4c3a69" stroke="#7c5c9d" stroke-width="${at(4)}"${dim ? ' opacity="0.45"' : ''}>${outer.join('')}</g>` +
      `<g fill="${lit}">${tile(78, 78, 100, 14)}</g>`
    );
  }

  /**
   * The KAOS panel key: the logo mark, a badge with how many clients are logged in, a back arrow when it goes
   * back; amber while hotkeys are suspended, dim while the engine isn't running. The title (the loaded
   * profile) is Stream Deck's. face, when the loaded profile's key has an icon, takes the logo's place:
   * { glyph, color } or { initials, color } or { image } (a portrait).
   */
  function panelKey({ connected, suspended, online, back, face }) {
    const accent = suspended ? COLORS.amber : COLORS.violet;
    const c = connected ? accent : dimmed(COLORS.violet);
    let body = `<rect width="144" height="144" fill="${BG}"/>`;
    const faceColor = connected ? face?.color || COLORS.violet : dimmed(face?.color || COLORS.violet);
    if (face?.image) body += portraitBody(face.image, !connected);
    else if (face?.glyph) body += glyphBody(face.glyph, faceColor);
    else if (face?.initials) body += initialsBody(face.initials, faceColor);
    else body += markBody(c, !connected);
    if (connected && online > 0) {
      body +=
        `<circle cx="120" cy="24" r="17" fill="${accent}"/>` +
        `<text x="120" y="${online > 9 ? 30 : 32}" text-anchor="middle" font-family="Bahnschrift, Segoe UI, Arial" font-weight="bold" font-size="${online > 9 ? 17 : 22}" fill="${BG}">${online > 99 ? '99' : online}</text>`;
    }
    if (back) body += `<path d="M30 12L16 24L30 36" fill="none" stroke="#ffffff" stroke-width="6" stroke-linecap="round" stroke-linejoin="round"/>`;
    body += frame(connected && suspended, accent);
    return uri(svg(body));
  }

  const api = { COLORS, panelKey, PROFILE_GLYPHS, glyphKey, glyphSvg, initialsKey, initialsOf, portraitKey };
  if (typeof module !== 'undefined' && module.exports) module.exports = api;
  else root.Icons = api;
})(this);
