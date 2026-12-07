import { api, ApiError } from './api';
import { blobExt } from './menuReader';

export type ImageTarget = 'products' | 'master';

/**
 * Attaches an image to a product or library item. Without `replace`, the server refuses when the item already has an
 * image (code image_exists): the caller must ask the user first and then call again with replace = true.
 */
export async function attachImage(target: ImageTarget, id: number, blob: Blob, name: string, replace = false): Promise<{ replaced: boolean }> {
  const fd = new FormData();
  const base = name.replace(/\.[^.]+$/, '').replace(/[^\p{L}\p{N}_-]+/gu, '-').slice(0, 60) || 'image';
  fd.append('file', blob, base + '.' + blobExt(blob));
  return api.upload(`/images/apply?target=${target}&id=${id}&replace=${replace}`, fd);
}

export const isImageExists = (e: unknown) => e instanceof ApiError && e.code === 'image_exists';

export interface MatchCandidate { id: number; sku: string | null; name: string; nameAr: string | null; imagePath: string | null; by: string }
export interface MatchResult { key: string; fileName: string; status: 'matched' | 'ambiguous' | 'none'; matches: MatchCandidate[] }

export async function matchImages(target: ImageTarget, items: { key: string; fileName: string; sku?: string; barcode?: string; name?: string }[]): Promise<MatchResult[]> {
  const out: MatchResult[] = [];
  for (let i = 0; i < items.length; i += 1000) {
    const r = await api.post<{ items: MatchResult[] }>('/images/match', { target, items: items.slice(i, i + 1000) });
    out.push(...r.items);
  }
  return out;
}
