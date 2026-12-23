const STORAGE = "obdcs.key";

/**
 * La clave de la sesión llega en el fragmento de la dirección que abre el servicio (no viaja en
 * ninguna petición). Se guarda en la pestaña y se quita de la barra.
 */
export function takeKeyFromAddress(): void {
  const match = /^#k=([A-Za-z0-9_-]+)$/.exec(window.location.hash);
  if (match) {
    window.sessionStorage.setItem(STORAGE, match[1]);
    window.history.replaceState(null, "", `${window.location.pathname}#/`);
  }
}

export function sessionKey(): string | null {
  return window.sessionStorage.getItem(STORAGE);
}
