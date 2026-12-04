// İstemcide üretilen kayıt kimliği (UUID v4). Sunucu aynı kimlikle tekrar gelen kaydı ikinci kez yazmaz.
// crypto.randomUUID yalnızca güvenli bağlamda (HTTPS / localhost) vardır; panel geliştirmede
// http://<yerel-ağ-IP> ile açılırsa onun yerine crypto.getRandomValues ile aynı biçimde üretilir.
export function newClientId(): string {
  if (typeof crypto.randomUUID === 'function') {
    return crypto.randomUUID();
  }
  const b = crypto.getRandomValues(new Uint8Array(16));
  b[6] = (b[6] & 0x0f) | 0x40; // sürüm 4
  b[8] = (b[8] & 0x3f) | 0x80; // RFC 4122 varyantı
  const h = Array.from(b, (x) => x.toString(16).padStart(2, '0')).join('');
  return `${h.slice(0, 8)}-${h.slice(8, 12)}-${h.slice(12, 16)}-${h.slice(16, 20)}-${h.slice(20)}`;
}
