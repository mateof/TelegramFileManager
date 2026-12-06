/** "Extract when the download finishes" of a download to the server. */
export interface AutoExtractOptions {
  extract: boolean;
  deleteAfter: boolean;
  password: string;
}

export const NO_AUTO_EXTRACT: AutoExtractOptions = { extract: false, deleteAfter: false, password: '' };

/** The fields of the download request (`extractArchives`...); nothing when it is off. */
export function autoExtractBody(options: AutoExtractOptions) {
  if (!options.extract) return {};
  return {
    extractArchives: true,
    deleteArchivesAfterExtract: options.deleteAfter,
    archivePassword: options.password || null
  };
}
