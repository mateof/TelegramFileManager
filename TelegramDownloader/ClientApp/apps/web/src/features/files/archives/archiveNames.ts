/**
 * Archive names, as the server recognises them (`ArchiveNames.cs`): single
 * archives and the volumes of multi-volume sets (`.part1.rar`, `.r00`,
 * `.7z.001`, `.z01`).
 */
const SINGLE = /\.(zip|rar|7z|tar|tgz|tbz2?|txz|gz|bz2|xz|zst|cbz|cbr|cb7)$/i;
const VOLUME = /(\.(7z|zip|rar|tar)\.\d{3}|\.r\d{2,3}|\.z\d{2})$/i;

export function isArchiveName(name: string): boolean {
  return SINGLE.test(name) || VOLUME.test(name);
}

/** "Fotos.zip" → "Fotos", "src.tar.gz" → "src", "Peli.part1.rar" → "Peli", "a.7z.001" → "a". */
export function archiveBaseName(name: string): string {
  return name
    .replace(/\.part\d+\.rar$/i, '')
    .replace(/\.(7z|zip|rar|tar)\.\d{3}$/i, '')
    .replace(/\.(r\d{2,3}|z\d{2})$/i, '')
    .replace(/\.tar\.(gz|bz2|xz|zst)$/i, '')
    .replace(SINGLE, '');
}
