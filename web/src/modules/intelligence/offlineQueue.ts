import { HttpError } from '../../services/http';
import type { FieldIssueInput } from '../../types/intelligence';

/**
 * Offline queue for field reports. A report made without network is kept on the device (IndexedDB) with a clientRequestId generated up front;
 * every retry sends the same id, and the server answers a repeat with the issue it already created – so a flaky connection never creates duplicates.
 * Photos carry their own ids for the same reason.
 */
export interface QueuedPhoto { clientRequestId: string; blob: Blob; fileName: string; stage: 'BEFORE' | 'AFTER' | 'GENERAL'; takenAt: string | null; latitude: number | null; longitude: number | null }
export interface QueuedReport {
  clientRequestId: string; projectId: number; input: FieldIssueInput; photos: QueuedPhoto[]; createdAt: string;
  attempts: number; lastError: string | null; /** the server refused the report (validation/permission): it will not succeed by retrying */ rejected: boolean;
  /** set once the issue exists on the server, so only the photos remain */ issueId: number | null;
}
export interface QueueStore {
  all(): Promise<QueuedReport[]>;
  put(r: QueuedReport): Promise<void>;
  remove(id: string): Promise<void>;
}

export function newRequestId(): string {
  const c = globalThis.crypto;
  if (c?.randomUUID) return c.randomUUID().replace(/-/g, '');
  return Array.from({ length: 32 }, () => Math.floor(Math.random() * 16).toString(16)).join('');
}

export function memoryStore(): QueueStore {
  const m = new Map<string, QueuedReport>();
  return {
    all: async () => [...m.values()].sort((a, b) => a.createdAt.localeCompare(b.createdAt)),
    put: async r => { m.set(r.clientRequestId, r); },
    remove: async id => { m.delete(id); },
  };
}

const DB = 'conbase-field', STORE = 'reports';
function open(): Promise<IDBDatabase> {
  return new Promise((resolve, reject) => {
    const req = indexedDB.open(DB, 1);
    req.onupgradeneeded = () => req.result.createObjectStore(STORE, { keyPath: 'clientRequestId' });
    req.onsuccess = () => resolve(req.result);
    req.onerror = () => reject(req.error);
  });
}
function tx<T>(mode: IDBTransactionMode, fn: (s: IDBObjectStore) => IDBRequest<T>): Promise<T> {
  return open().then(db => new Promise<T>((resolve, reject) => {
    const r = fn(db.transaction(STORE, mode).objectStore(STORE));
    r.onsuccess = () => { resolve(r.result); db.close(); };
    r.onerror = () => { reject(r.error); db.close(); };
  }));
}
export function indexedDbStore(): QueueStore {
  return {
    all: async () => ((await tx<QueuedReport[]>('readonly', s => s.getAll() as IDBRequest<QueuedReport[]>)) ?? []).sort((a, b) => a.createdAt.localeCompare(b.createdAt)),
    put: async r => { await tx('readwrite', s => s.put(r)); },
    remove: async id => { await tx('readwrite', s => s.delete(id)); },
  };
}

let shared: QueueStore | null = null;
/** IndexedDB when the browser has it; otherwise an in-memory queue for this session only. */
export function fieldQueue(): QueueStore {
  shared ??= typeof indexedDB !== 'undefined' ? indexedDbStore() : memoryStore();
  return shared;
}

/** Network down / timeout / server busy: worth retrying later. A 4xx answer is a decision of the server and is kept for the user to look at. */
export function isTransient(e: unknown): boolean {
  if (e instanceof HttpError) return e.status === 408 || e.status === 429 || e.status >= 500;
  return true;
}

export interface Sender {
  createIssue(projectId: number, input: FieldIssueInput): Promise<{ id: number }>;
  addPhoto(issueId: number, p: QueuedPhoto): Promise<unknown>;
}

export interface FlushResult { sent: number; failed: number; rejected: number }

/** Sends queued reports in order. Stops at the first transient failure (still offline) and keeps everything not confirmed by the server. */
export async function flushQueue(store: QueueStore, send: Sender): Promise<FlushResult> {
  const out: FlushResult = { sent: 0, failed: 0, rejected: 0 };
  for (const r of await store.all()) {
    if (r.rejected) { out.rejected++; continue; }
    try {
      if (r.issueId == null) {
        r.issueId = (await send.createIssue(r.projectId, { ...r.input, clientRequestId: r.clientRequestId })).id;
        await store.put(r);
      }
      while (r.photos.length > 0) {
        await send.addPhoto(r.issueId, r.photos[0]);
        r.photos = r.photos.slice(1);
        await store.put(r);
      }
      await store.remove(r.clientRequestId);
      out.sent++;
    } catch (e) {
      r.attempts++;
      r.lastError = e instanceof Error ? e.message : String(e);
      if (isTransient(e)) { await store.put(r); out.failed++; break; }
      r.rejected = true;
      await store.put(r);
      out.rejected++;
    }
  }
  return out;
}
