namespace YTMPresence.TrayWpf;

public static partial class UiText
{
  public static string ConnectedWaiting => T(
      de: "Verbunden · Warte auf Musik",
      en: "Connected · Waiting for music",
      es: "Conectado · Esperando música");

  public static string NoDiscordResponse => T(
      de: "Noch keine Rückmeldung",
      en: "No response yet",
      es: "Aún sin respuesta");

  public static string ClearPending => T(
      de: "Löschen noch nicht bestätigt",
      en: "Clear not yet confirmed",
      es: "Borrado sin confirmar");

  public static string ClearConfirmed => T(
      de: "Löschen bestätigt",
      en: "Clear confirmed",
      es: "Borrado confirmado");

  public static string Hidden => T(de: "Anzeige aus", en: "Sharing off", es: "Visibilidad desactivada");
  public static string Advertisement => T(de: "Werbung", en: "Advertisement", es: "Anuncio");

  public static string DiagLabelEndpoint => T(de: "Endpunkt", en: "Endpoint", es: "Dirección");
  public static string DiagLabelTrack => T(de: "Titel", en: "Track", es: "Pista");
  public static string DiagLabelExtension => T(de: "Erweiterung", en: "Extension", es: "Extensión");
  public static string DiagPlaying => T(de: "läuft", en: "playing", es: "en reproducción");
  public static string DiagPaused => T(de: "pausiert", en: "paused", es: "en pausa");

  public static string DiagPrivacyHint => T(
      de: "Kopierter Text und ZIP-Bericht enthalten keine Dateipfade, Titeldaten oder Logs.",
      en: "The copied text and ZIP report omit file paths, track details and logs.",
      es: "El texto copiado y el informe ZIP omiten rutas de archivos, datos de las pistas y registros.");
}
