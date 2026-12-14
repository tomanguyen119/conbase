import type { PasskeyAssertion, PasskeyAttestation, WebAuthnOptionsResponse } from '../types/security';

// The private key never leaves the authenticator: the browser only returns signed data that the server verifies with the stored public key.

export function b64urlToBytes(s: string): Uint8Array {
  const b64 = s.replace(/-/g, '+').replace(/_/g, '/') + '==='.slice((s.length + 3) % 4);
  const bin = atob(b64);
  const out = new Uint8Array(bin.length);
  for (let i = 0; i < bin.length; i++) out[i] = bin.charCodeAt(i);
  return out;
}

export function bytesToB64url(buf: ArrayBuffer | Uint8Array): string {
  const bytes = buf instanceof Uint8Array ? buf : new Uint8Array(buf);
  let bin = '';
  for (const b of bytes) bin += String.fromCharCode(b);
  return btoa(bin).replace(/\+/g, '-').replace(/\//g, '_').replace(/=+$/, '');
}

export const passkeySupported = () =>
  typeof window !== 'undefined' && !!window.PublicKeyCredential && !!navigator.credentials && window.isSecureContext;

type Descriptor = { type: 'public-key'; id: string; transports?: string[] };

function descriptors(list: unknown): PublicKeyCredentialDescriptor[] {
  return ((list as Descriptor[] | undefined) ?? []).map(d => ({ type: 'public-key', id: b64urlToBytes(d.id), transports: d.transports as AuthenticatorTransport[] | undefined }));
}

/** Readable message for the usual WebAuthn failures (user cancelled, timeout, unknown key). */
export function passkeyError(e: unknown): string {
  const name = e instanceof DOMException ? e.name : '';
  if (name === 'NotAllowedError' || name === 'AbortError') return 'Đã hủy hoặc hết thời gian xác thực passkey.';
  if (name === 'InvalidStateError') return 'Thiết bị này đã đăng ký passkey cho tài khoản.';
  if (name === 'SecurityError') return 'Trình duyệt từ chối passkey cho địa chỉ này (cần HTTPS và đúng tên miền).';
  if (name === 'NotSupportedError') return 'Thiết bị không hỗ trợ loại passkey được yêu cầu.';
  return e instanceof Error ? e.message : 'Không xác thực được passkey.';
}

export async function getAssertion(o: WebAuthnOptionsResponse): Promise<PasskeyAssertion> {
  const pk = o.publicKey as { challenge: string; rpId: string; timeout: number; userVerification: UserVerificationRequirement; allowCredentials?: unknown };
  const cred = (await navigator.credentials.get({
    publicKey: {
      challenge: b64urlToBytes(pk.challenge), rpId: pk.rpId, timeout: pk.timeout, userVerification: pk.userVerification,
      allowCredentials: descriptors(pk.allowCredentials),
    },
  })) as PublicKeyCredential | null;
  if (!cred) throw new Error('Không nhận được passkey.');
  const r = cred.response as AuthenticatorAssertionResponse;
  return {
    requestId: o.requestId, credentialId: bytesToB64url(cred.rawId), clientDataJson: bytesToB64url(r.clientDataJSON),
    authenticatorData: bytesToB64url(r.authenticatorData), signature: bytesToB64url(r.signature),
    userHandle: r.userHandle && r.userHandle.byteLength ? bytesToB64url(r.userHandle) : null,
  };
}

export async function createCredential(o: WebAuthnOptionsResponse, name: string): Promise<PasskeyAttestation> {
  const pk = o.publicKey as {
    rp: PublicKeyCredentialRpEntity; user: { id: string; name: string; displayName: string }; challenge: string;
    pubKeyCredParams: PublicKeyCredentialParameters[]; timeout: number; attestation: AttestationConveyancePreference;
    authenticatorSelection: AuthenticatorSelectionCriteria; excludeCredentials?: unknown;
  };
  const cred = (await navigator.credentials.create({
    publicKey: {
      rp: pk.rp, user: { ...pk.user, id: b64urlToBytes(pk.user.id) }, challenge: b64urlToBytes(pk.challenge),
      pubKeyCredParams: pk.pubKeyCredParams, timeout: pk.timeout, attestation: pk.attestation,
      authenticatorSelection: pk.authenticatorSelection, excludeCredentials: descriptors(pk.excludeCredentials),
    },
  })) as PublicKeyCredential | null;
  if (!cred) throw new Error('Không tạo được passkey.');
  const r = cred.response as AuthenticatorAttestationResponse;
  const transports = typeof r.getTransports === 'function' ? r.getTransports() : [];
  return {
    requestId: o.requestId, name, clientDataJson: bytesToB64url(r.clientDataJSON), attestationObject: bytesToB64url(r.attestationObject),
    transports: transports.length ? transports : null,
  };
}
