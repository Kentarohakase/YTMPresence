using System.Globalization;

namespace YTMPresence.TrayWpf;

public static partial class UiText
{
  private static string Lang =>
      CultureInfo.CurrentUICulture.TwoLetterISOLanguageName.ToLowerInvariant();

  public static string AppName => "YTM Presence";

  public static string AppVersion(string version) => T(
      de: $"Version: {version}",
      en: $"Version: {version}",
      es: $"Versión: {version}"
  );

  public static string AlreadyRunningMessage => T(
      de: "YTM Presence läuft bereits für diesen Benutzer.",
      en: "YTM Presence is already running for this user.",
      es: "YTM Presence ya se está ejecutando para este usuario."
  );

  public static string StartupErrorMessage => T(
      de: "Die App konnte nicht korrekt gestartet werden. Details findest du im Log.",
      en: "The app could not be started correctly. See the log for details.",
      es: "La aplicación no se pudo iniciar correctamente. Consulta el registro para ver los detalles."
  );

  public static string UnexpectedErrorMessage => T(
      de: "Es ist ein Fehler aufgetreten. Details findest du im Log.",
      en: "An error occurred. See the log for details.",
      es: "Se produjo un error. Consulta el registro para ver los detalles."
  );

  public static string TokenRenewedTitle => T(
      de: "Token erneuert",
      en: "Token renewed",
      es: "Token renovado"
  );

  public static string TokenRenewedMessage => T(
      de: "Neuer Token wurde generiert und in die Zwischenablage kopiert.",
      en: "A new token was generated and copied to the clipboard.",
      es: "Se generó un nuevo token y se copió al portapapeles."
  );

  public static string TokenCopyTitle => T(
      de: "Token kopiert",
      en: "Token copied",
      es: "Token copiado"
  );

  public static string TokenCopyMessage => T(
      de: "Token wurde in die Zwischenablage kopiert.",
      en: "The token was copied to the clipboard.",
      es: "El token se copió al portapapeles."
  );

  public static string ErrorTitle => T(
      de: "Fehler",
      en: "Error",
      es: "Error"
  );

  public static string ServerStarting => T(
      de: "Server: startet…",
      en: "Server: starting…",
      es: "Servidor: iniciando…"
  );

  public static string ServerStopped => T(
      de: "Server: gestoppt",
      en: "Server: stopped",
      es: "Servidor: detenido"
  );

  public static string ServerStartFailed => T(
      de: "Der Server konnte nicht starten. Prüfe Host und Port in den Einstellungen und wähle „Speichern“, um es erneut zu versuchen.",
      en: "The server could not start. Check the host and port in Settings, then choose “Save” to retry.",
      es: "No se pudo iniciar el servidor. Revisa el host y el puerto en Configuración y pulsa Guardar para volver a intentarlo.");

  public static string ServerPortInUse(int port) => T(
      de: $"Server: Port {port} belegt",
      en: $"Server: port {port} in use",
      es: $"Servidor: puerto {port} en uso"
  );

  // Windows kürzt Benachrichtigungstexte; deshalb knapp halten.
  public static string PortInUseMessage(int port) => T(
      de: $"Port {port} ist belegt. Gib ihn frei und speichere die Einstellungen erneut. Du kannst auch im Companion und in der Erweiterung einen anderen Port wählen.",
      en: $"Port {port} is in use. Free the port and save Settings again, or choose a different port in both the companion and the extension.",
      es: $"Otro programa ya usa el puerto {port}. Ciérralo o elige otro puerto en la configuración e introduce la nueva dirección en la extensión."
  );

  public static string ServerRunning(string host, int port, string path) => T(
      de: $"Server: läuft ({host}:{port}{path})",
      en: $"Server: running ({host}:{port}{path})",
      es: $"Servidor: activo ({host}:{port}{path})"
  );

  public static string Disconnected => T("Keine Verbindung zur Erweiterung", "Extension disconnected", "Extensión desconectada");
  public static string ActiveSource(string source, int count) => T(
      $"Quelle: {source} · Verbunden: {count}",
      $"Source: {source} · Connected: {count}",
      $"Fuente: {source} · Conexiones: {count}");

  public static string DiscordAccepted => T("Letzte Meldung bestätigt", "Last update accepted", "Último cambio aceptado");
  public static string DiscordDeclined => T("Meldung abgelehnt", "Update rejected", "Cambio rechazado");
  public static string DiscordFailed => T("Verbindung fehlgeschlagen", "Connection failed", "Error de conexión");

  public static string DiscordNoReply => T(
      de: "Discord: keine Antwort",
      en: "Discord: no reply",
      es: "Discord: sin respuesta"
  );

  public static string DiscordNotRunning => T(
      de: "Discord: nicht gestartet",
      en: "Discord: not running",
      es: "Discord: no iniciado"
  );

  public static string TrackInfo(bool isPlaying, string value)
      => $"{(isPlaying ? "▶" : "Ⅱ")} {value}";

  public static string SecurityNone => T(
      de: "Sicherheit: —",
      en: "Security: —",
      es: "Seguridad: —"
  );

  public static string SecurityOk => T(
      de: "Sicherheit: OK",
      en: "Security: ok",
      es: "Seguridad: ok"
  );

  private static string InvalidTokens(int count) => count == 1
      ? T("1 ungültiger Token", "1 invalid token", "1 token inválido")
      : T($"{count} ungültige Token", $"{count} invalid tokens", $"{count} tokens inválidos");

  public static string SecurityInvalid(int count, string? ageSuffix)
      => $"{DiagLabelSecurity}: {InvalidTokens(count)}{ageSuffix}";

  public static string AutostartEnable => T(
      de: "Autostart aktivieren",
      en: "Enable autostart",
      es: "Activar inicio automático"
  );
  public static string AutostartUnavailable => T(
      "Autostart nicht verfügbar", "Autostart unavailable", "Inicio automático no disponible");
  public static string AutostartFailed => T(
      "Windows konnte die Autostart-Einstellung nicht speichern.",
      "Windows could not save the autostart setting.",
      "Windows no pudo guardar la configuración de inicio automático.");

  public static string ShowInDiscord => T("In Discord anzeigen", "Show in Discord", "Mostrar en Discord");
  public static string CopySongLink => T("Songlink kopieren", "Copy song link", "Copiar enlace de la canción");
  public static string SongChanged => T(
      "Der Song ist nicht mehr aktuell. Öffne das Menü erneut.",
      "The track changed or expired. Open the menu again.",
      "La canción cambió o caducó. Vuelve a abrir el menú.");
  public static string DisplayMenu => T("Anzeige", "Display", "Visualización");
  public static string OnlyShowWhenPlaying => T("Nur bei Wiedergabe", "Only while playing", "Solo durante la reproducción");
  public static string SetupMenu => T("Einrichtung", "Setup", "Configuración inicial");
  public static string MaintenanceMenu => T("Wartung", "Maintenance", "Mantenimiento");

  public static string SettingsSaveFailed => T(
      "Speichern fehlgeschlagen. Die bisherigen Einstellungen bleiben aktiv.",
      "Could not save your settings. Your previous settings are still active.",
      "No se pudieron guardar los cambios. La configuración anterior sigue activa.");

  public static string HiddenForSession => T(
      "Die Anzeige ist für diese Sitzung aus. Speichern fehlgeschlagen. Nach einem Neustart kann Discord wieder den Titel anzeigen.",
      "Sharing is off for this session. The setting could not be saved. Discord may show your music again after a restart.",
      "La opción se desactivó para esta sesión. No se pudo guardar. Discord podría volver a mostrar tu música al reiniciar.");

  public static string TokenRenewedCopyFailed => T(
      "Der neue Token ist aktiv. Kopiere ihn erneut über das Menü Einrichtung.",
      "The new token is active. Try copying it again from the Setup menu.",
      "El token nuevo está activo. Vuelve a copiarlo desde Configuración inicial.");

  public static string CopyToken => T(
      de: "Token kopieren",
      en: "Copy token",
      es: "Copiar token"
  );

  public static string GenerateNewToken => T(
      de: "Neuen Token generieren",
      en: "Generate new token",
      es: "Generar nuevo token"
  );

  public static string Settings => T(
      de: "Einstellungen…",
      en: "Settings…",
      es: "Configuración…"
  );

  public static string Diagnostics => T(
      de: "Diagnose öffnen",
      en: "Open diagnostics",
      es: "Abrir diagnostico"
  );

  public static string CheckForUpdates => T(
      de: "Nach Updates suchen",
      en: "Check for updates",
      es: "Buscar actualizaciones"
  );

  public static string UpdateChecking => T(
      de: "Suche nach Updates…",
      en: "Checking for updates…",
      es: "Buscando actualizaciones…"
  );

  public static string UpdateAvailable(string version) => T(
      de: $"Update verfügbar: {version}",
      en: $"Update available: {version}",
      es: $"Actualización disponible: {version}"
  );

  public static string DownloadUpdate(string version) => T(
      de: $"Update {version} anzeigen",
      en: $"View update {version}",
      es: $"Ver actualización {version}"
  );

  public static string UpdateAvailableMessage(string version) => T(
      de: $"YTMPresence {version} ist verfügbar. Klicke hier für Details.",
      en: $"YTMPresence {version} is available. Click here for details.",
      es: $"YTMPresence {version} está disponible. Haz clic para ver los detalles."
  );

  // Release ohne Setup-Datei: Der Klick öffnet nur die Release-Seite.
  public static string UpdateAvailableReleaseMessage(string version) => T(
      de: $"YTMPresence {version} ist verfügbar. Klicke hier, um die Release-Seite zu öffnen.",
      en: $"YTMPresence {version} is available. Click here to open the release page.",
      es: $"YTMPresence {version} está disponible. Haz clic aquí para abrir la página de la versión."
  );

  public static string NoUpdateAvailable(string version) => T(
      de: $"Du verwendest bereits die aktuelle Version ({version}).",
      en: $"You are already using the latest version ({version}).",
      es: $"Ya estás usando la versión actual ({version})."
  );

  public static string UpdateCheckFailed => T(
      de: "Die aktuelle Version konnte nicht ermittelt werden. Prüfe deine Internetverbindung und versuche es später erneut.",
      en: "Could not check the latest version. Check your internet connection and try again later.",
      es: "No se pudo consultar la última versión. Comprueba tu conexión e inténtalo más tarde."
  );

  public static string OpenLatestRelease => T(
      de: "Neuestes Release öffnen",
      en: "Open latest release",
      es: "Abrir última versión"
  );

  public static string OpenOnboarding => T(
      de: "Erste Schritte öffnen",
      en: "Open first steps",
      es: "Abrir primeros pasos"
  );

  public static string OpenYtm => T(
      de: "YouTube Music öffnen",
      en: "Open YouTube Music",
      es: "Abrir YouTube Music"
  );

  public static string OpenLog => T(
      de: "Log öffnen",
      en: "Open log",
      es: "Abrir registro"
  );

  public static string OpenLogFolder => T(
      de: "Log-Ordner öffnen",
      en: "Open log folder",
      es: "Abrir carpeta de registros"
  );
  public static string OpenLogFailed => T(
      "Die Logdatei oder ihr Ordner konnte nicht geöffnet werden.",
      "Could not open the log file or its folder.",
      "No se pudo abrir el archivo de registro o su carpeta.");

  public static string Exit => T(
      de: "Beenden",
      en: "Exit",
      es: "Salir"
  );

  public static string TooltipActive => T(
      de: "aktiv",
      en: "active",
      es: "activo"
  );

  public static string TooltipWaiting => T(
      de: "wartet",
      en: "waiting",
      es: "esperando"
  );

  public static string AgeText(TimeSpan age)
  {
    if (age < TimeSpan.FromSeconds(5))
      return T("gerade eben", "just now", "ahora mismo");
    if (age < TimeSpan.FromMinutes(1))
      return T($"vor {age.Seconds} Sek.", $"{age.Seconds} sec ago", $"hace {age.Seconds} s");
    if (age < TimeSpan.FromHours(1))
      return T($"vor {age.Minutes} Min.", $"{age.Minutes} min ago", $"hace {age.Minutes} min");
    if (age < TimeSpan.FromDays(1))
      return T($"vor {age.Hours} Std.", $"{age.Hours} h ago", $"hace {age.Hours} h");
    if (age.Days == 1)
      return T("vor einem Tag", "1 day ago", "hace un día");
    return T($"vor {age.Days} Tagen", $"{age.Days} days ago", $"hace {age.Days} días");
  }

  // --- Fenster-Texte (per x:Static aus den XAML-Fenstern referenziert) ---
  // es spiegelt bewusst den englischen Text; Zielsprachen für 1.0 sind DE/EN.

  // Gemeinsame Buttons/Labels
  public static string ButtonCopy => T(de: "Kopieren", en: "Copy", es: "Copy");
  public static string ButtonCancel => T(de: "Abbrechen", en: "Cancel", es: "Cancel");
  public static string ButtonSave => T(de: "Speichern", en: "Save", es: "Save");
  public static string LabelSecurityToken => T(de: "Sicherheitstoken", en: "Security token", es: "Security token");
  public static string LabelCompanionUrl => T(de: "Companion-URL", en: "Companion URL", es: "Companion URL");

  // OnboardingWindow
  public static string OnboardingWindowTitle => T(de: "YTM Presence Erste Schritte", en: "YTM Presence – Getting started", es: "YTM Presence – Getting started");
  public static string OnboardingHeading => T(de: "YTM Presence einrichten", en: "Set up YTM Presence", es: "Set up YTM Presence");
  public static string OnboardingIntro => T(de: "So verbindest du die Browsererweiterung in vier Schritten mit dem Companion.", en: "Follow these four steps to connect your browser extension to the companion.", es: "Sigue estos cuatro pasos para conectar la extensión del navegador con la aplicación.");
  public static string OnboardingInstructions => T(de: "Öffne in Chrome oder Edge die Erweiterungsverwaltung, aktiviere den Entwicklermodus und wähle „Entpackt laden“. Wähle den Ordner YTMPresence/extension aus dem Repository. Deaktiviere andere YTMPresence-Versionen und fahre dann mit Schritt 2 fort. Lade vorhandene YouTube-Music-Tabs neu.", en: "In Chrome or Edge, open extension management, enable developer mode and choose “Load unpacked”. Select the repository’s YTMPresence/extension folder. Disable other YTMPresence versions, then continue with step 2. Reload existing YouTube Music tabs.", es: "In Chrome or Edge, open extension management, enable developer mode and choose “Load unpacked”. Select the repository’s YTMPresence/extension folder. Disable other YTMPresence versions, then continue with step 2. Reload existing YouTube Music tabs.");
  public static string ButtonLater => T(de: "Später", en: "Later", es: "Later");
  public static string ButtonDone => T(de: "Fertig", en: "Done", es: "Done");
  public static string ButtonSettingsShort => T(de: "Einstellungen", en: "Settings", es: "Settings");
  public static string ButtonYouTubeMusic => T(de: "YouTube Music", en: "YouTube Music", es: "YouTube Music");

  public static string OnboardingStepInstall => T(de: "1. Extension installieren", en: "1. Install the extension", es: "1. Install the extension");

  public static string OnboardingInstallHint => T(de: "Für Chrome und Edge ist die Extension im Chrome Web Store verfügbar. Für Firefox gilt die verlinkte Anleitung.", en: "For Chrome and Edge, the extension is available in the Chrome Web Store. For Firefox, follow the linked instructions.", es: "For Chrome and Edge, the extension is available in the Chrome Web Store. For Firefox, follow the linked instructions.");

  public static string OnboardingStoreButton => T(de: "Chrome / Edge: Web Store", en: "Chrome / Edge: Web Store", es: "Chrome / Edge: Web Store");

  public static string OnboardingFirefoxButton => T(de: "Firefox-Anleitung", en: "Firefox instructions", es: "Firefox instructions");

  public static string OnboardingStepToken => T(de: "2. Token kopieren", en: "2. Copy the token", es: "2. Copy the token");

  public static string OnboardingCopyUrlButton => T(de: "Companion-URL kopieren", en: "Copy companion URL", es: "Copy companion URL");

  public static string OnboardingStepCheck => T(de: "3. In den Optionen speichern und prüfen", en: "3. Save and check in options", es: "3. Save and check in options");

  public static string OnboardingCheckHint => T(de: "Öffne im Browser die Optionen der YTMPresence-Extension, füge den Token ein und wähle „Speichern und prüfen“. Erst „Companion verbunden“ bestätigt die Verbindung.", en: "In the browser, open the YTMPresence extension options, paste the token and choose “Save and check”. Only “Companion connected” confirms the connection.", es: "In the browser, open the YTMPresence extension options, paste the token and choose “Save and check”. Only “Companion connected” confirms the connection.");

  public static string OnboardingScopeHint => T(de: "Jedes Browserprofil und jede Store- oder lokale Installation hat eigene Einstellungen. Aktiviere nur eine YTMPresence-Extension je Profil. Lade nach einem Extension-Wechsel vorhandene YouTube-Music-Tabs neu.", en: "Each browser profile and each store or local installation has its own settings. Enable only one YTMPresence extension per profile. Reload existing YouTube Music tabs after switching extensions.", es: "Each browser profile and each store or local installation has its own settings. Enable only one YTMPresence extension per profile. Reload existing YouTube Music tabs after switching extensions.");

  public static string OnboardingAdvanced => T(de: "Erweiterte Einstellungen: Companion-URL", en: "Advanced settings: companion URL", es: "Advanced settings: companion URL");

  public static string OnboardingUrlHint => T(de: "Nur bei einer abweichenden Adresse: Speichere und prüfe diese URL in den erweiterten Extension-Einstellungen.", en: "Only when using a different address: save and check this URL in the extension’s advanced settings.", es: "Only when using a different address: save and check this URL in the extension’s advanced settings.");

  public static string OnboardingStepMusic => T(de: "4. YouTube Music öffnen", en: "4. Open YouTube Music", es: "4. Open YouTube Music");

  public static string OnboardingMusicHint => T(de: "Lade vorhandene Tabs nach einem Extension-Wechsel neu und starte dann einen Titel. Eine bestätigte Companion-Verbindung bestätigt noch keine Discord-Presence: Prüfe die Anzeige in Discord. Du kannst die Einrichtung mit „Fertig“ selbst abschließen oder mit „Später“ verlassen.", en: "Reload existing tabs after switching extensions, then start a track. A confirmed companion connection does not confirm Discord presence: check the display in Discord. You can manually complete setup with “Done” or leave with “Later”.", es: "Reload existing tabs after switching extensions, then start a track. A confirmed companion connection does not confirm Discord presence: check the display in Discord. You can manually complete setup with “Done” or leave with “Later”.");

  public static string OnboardingDeveloper => T(de: "Für Entwickler: entpackte Extension", en: "For developers: unpacked extension", es: "For developers: unpacked extension");

  public static string OnboardingTokenCopied => T(de: "Token kopiert. Füge ihn jetzt in den Extension-Optionen ein und wähle „Speichern und prüfen“.", en: "Token copied. Paste it in the extension options, then save and check.", es: "Token copied. Paste it in the extension options, then save and check.");

  public static string OnboardingUrlCopied => T(de: "URL kopiert. Füge sie bei Bedarf in den erweiterten Extension-Einstellungen ein.", en: "URL copied. If needed, paste it in the extension’s advanced settings.", es: "URL copied. If needed, paste it in the extension’s advanced settings.");

  public static string OnboardingCopyFailed => T("Die Zwischenablage ist nicht verfügbar. Versuche es erneut.", "The clipboard is unavailable. Try again.", "El portapapeles no está disponible. Inténtalo de nuevo.");

  public static string OnboardingSaveFailed => T(de: "Der Abschluss konnte nicht gespeichert werden. Wähle erneut „Fertig“ oder schließe mit „Später“.", en: "Could not save completion. Choose “Done” again or close with “Later”.", es: "Could not save completion. Choose “Done” again or close with “Later”.");

  public static string OnboardingOpenLinkFailed => T(de: "Der Link konnte nicht geöffnet werden. Öffne die Anleitung oder YouTube Music selbst im Browser.", en: "Could not open the link. Open the corresponding instructions or YouTube Music manually in your browser.", es: "Could not open the link. Open the corresponding instructions or YouTube Music manually in your browser.");

  // SettingsWindow
  public static string SettingsWindowTitle => T(de: "YTM Presence Einstellungen", en: "YTM Presence settings", es: "YTM Presence settings");
  public static string GroupConnection => T(de: "Verbindung", en: "Connection", es: "Connection");
  public static string ButtonNew => T(de: "Neu", en: "New", es: "New");
  public static string LabelHost => T(de: "Host", en: "Host", es: "Host");
  public static string LabelPort => T(de: "Port", en: "Port", es: "Port");
  public static string LabelWebSocketPath => T(de: "WebSocket-Pfad", en: "WebSocket path", es: "WebSocket path");
  public static string GroupPresence => T(de: "Presence", en: "Presence", es: "Presence");
  public static string LabelDiscordUpdateInterval => T(de: "Discord-Intervall (Sekunden)", en: "Discord update interval (seconds)", es: "Discord update interval (seconds)");
  public static string LabelIdleClearSeconds => T(de: "Inaktivität bis zum Ausblenden (Sekunden)", en: "Idle time before hiding activity (seconds)", es: "Idle time before hiding activity (seconds)");
  public static string LabelPausedClearSeconds => T(de: "Pause bis zum Ausblenden (Sekunden)", en: "Pause before hiding activity (seconds)", es: "Pause before hiding activity (seconds)");
  public static string LabelAds => T(de: "Werbung", en: "Ads", es: "Ads");
  public static string AdShowAdvertisement => T(de: "Als Werbung anzeigen", en: "Show as ad", es: "Show as ad");
  public static string AdIgnore => T(de: "Ignorieren", en: "Ignore", es: "Ignore");
  public static string AdClear => T(de: "Presence löschen", en: "Clear presence", es: "Clear presence");
  public static string SettingsOnlyShowWhenPlaying => T(de: "Presence nur anzeigen, wenn Musik läuft", en: "Only show presence while music plays", es: "Only show presence while music plays");
  public static string SettingsShowAlbumArtInDiscord => T(de: "Album-Cover in Discord anzeigen", en: "Show album art in Discord", es: "Show album art in Discord");
  public static string SettingsShowTrackTitleInStatus => T(de: "Songtitel in der Discord-Statuszeile anzeigen", en: "Show the song title in Discord's status line", es: "Show the song title in Discord's status line");
  public static string SettingsShowTrackTitleInStatusHint => T(de: "In der Mitgliederliste steht dann „Hört <Titel>“ statt „Hört YouTube Music“.", en: "The member list then shows “Listening to <title>” instead of “Listening to YouTube Music”.", es: "The member list then shows “Listening to <title>” instead of “Listening to YouTube Music”.");
  public static string SettingsShowAlbumArtInDiscordHint => T(de: "Discord lädt das Cover selbst von den Bild-Servern von YouTube Music. Ohne Cover erscheint das Logo von YTM Presence.", en: "Discord loads the cover itself from YouTube Music's image servers. Without a cover, the YTM Presence logo is shown.", es: "Discord loads the cover itself from YouTube Music's image servers. Without a cover, the YTM Presence logo is shown.");
  public static string GroupDiscord => T(de: "Discord", en: "Discord", es: "Discord");
  public static string LabelClientId => T(de: "Client ID", en: "Client ID", es: "Client ID");
  public static string SettingsTokenCopied => T(de: "Token kopiert.", en: "Token copied.", es: "Token copied.");
  public static string SettingsTokenCopyFailed => T(de: "Token konnte nicht kopiert werden.", en: "The token could not be copied.", es: "The token could not be copied.");
  public static string SettingsTokenGenerated => T("Speichere den neuen Token. Danach kannst du ihn im Tray unter Einrichtung kopieren.", "Save the new token, then copy it from Setup in the tray menu.", "Guarda el nuevo token y cópialo desde Configuración inicial en el menú de la bandeja.");
  public static string SettingsHostEmpty => T(de: "Host darf nicht leer sein.", en: "Host must not be empty.", es: "Host must not be empty.");
  public static string SettingsHostInvalid => T(de: "Gib einen Hostnamen oder eine IP-Adresse ohne Port ein, zum Beispiel 127.0.0.1.", en: "Enter a host name or IP address without a port, such as 127.0.0.1.", es: "Escribe un nombre de host o una dirección IP sin puerto, por ejemplo 127.0.0.1.");
  public static string SettingsWebSocketPathEmpty => T(de: "WebSocket-Pfad darf nicht leer sein.", en: "WebSocket path must not be empty.", es: "WebSocket path must not be empty.");
  public static string SettingsWebSocketPathInvalid => T(de: "Gib einen Pfad wie /ws ein. Leerzeichen, Backslash, ? und # sind nicht erlaubt.", en: "Enter a path such as /ws. Spaces, backslashes, ? and # are not allowed.", es: "Introduce una ruta como /ws. No se permiten espacios, barras inversas, ? ni #.");
  public static string SettingsClientIdEmpty => T(de: "Discord Client ID darf nicht leer sein.", en: "Discord client ID must not be empty.", es: "Discord client ID must not be empty.");
  public static string SettingsNotANumber(string label) => T(de: $"{label} muss eine Zahl sein.", en: $"{label} must be a number.", es: $"{label} must be a number.");
  public static string SettingsOutOfRange(string label, int min, int max) => T(de: $"{label} muss zwischen {min} und {max} liegen.", en: $"{label} must be between {min} and {max}.", es: $"{label} must be between {min} and {max}.");

  public static string OpenYouTubeMusicFailed => T(
      de: "YouTube Music konnte nicht geöffnet werden.",
      en: "YouTube Music could not be opened.",
      es: "YouTube Music could not be opened.");

  // --- Diagnosefenster ---------------------------------------------------

  public static string DiagUnknown => T(de: "Unbekannt", en: "Unknown", es: "Unknown");
  public static string DiagNoServerData => T(de: "Keine Serverdaten", en: "No server data", es: "No server data");
  public static string DiagNoTrack => T(de: "Kein Track", en: "No track", es: "Sin pista");
  public static string DiagServerRunning => T(de: "Läuft", en: "Running", es: "Running");
  public static string DiagServerStopped => T(de: "Gestoppt", en: "Stopped", es: "Stopped");
  public static string DiagNever => T(de: "nie", en: "never", es: "never");
  public static string DiagSecurityOk => T(de: "OK", en: "OK", es: "OK");

  public static string DiagExtensionConnected(int clients, string age) => T(
      de: $"Verbunden ({clients}), letzte Daten: {age}",
      en: $"Connected ({clients}), last data: {age}",
      es: $"Connected ({clients}), last data: {age}");

  public static string DiagSelectedSource(string source, string? extensionVersion) => extensionVersion is null
      ? T(de: $" · Quelle: {source}", en: $" · source: {source}", es: $" · source: {source}")
      : T(de: $" · Quelle: {source}, Extension {extensionVersion}",
          en: $" · source: {source}, extension {extensionVersion}",
          es: $" · source: {source}, extension {extensionVersion}");

  public static string DiagExtensionDisconnected(string age) => T(
      de: $"Nicht verbunden, letzte Daten: {age}",
      en: $"Not connected, last data: {age}",
      es: $"Not connected, last data: {age}");

  public static string DiagDiscordOk(string age) => T(
      de: $"OK, letzter Erfolg: {age}",
      en: $"OK, last success: {age}",
      es: $"OK, last success: {age}");

  public static string DiagDiscordError(string message) => T(
      de: $"Fehler: {message}",
      en: $"Error: {message}",
      es: $"Error: {message}");

  public static string DiagDiscordRejected(string message) => T(
      de: $"Abgelehnt: {message}",
      en: $"Rejected: {message}",
      es: $"Rejected: {message}");

  public static string DiagDiscordNoReply => T(
      de: "Keine Antwort von Discord",
      en: "No reply from Discord",
      es: "No reply from Discord");

  public static string DiagDiscordNotRunning => T(
      de: "Die Discord-Desktop-App läuft nicht. Nach ihrem Start verbindet sich YTMPresence von selbst.",
      en: "The Discord desktop app is not running. YTMPresence connects by itself once it starts.",
      es: "The Discord desktop app is not running. YTMPresence connects by itself once it starts.");

  public static string DiagInvalidTokens(int count, string age) => InvalidTokens(count) + T(
      de: $", zuletzt: {age}",
      en: $", last: {age}",
      es: $", último: {age}");

  public static string DiagUpdateCheckNever => T(
      de: "Noch nie erfolgreich durchgelaufen",
      en: "Has never completed successfully",
      es: "Has never completed successfully");

  public static string DiagUpdateCheckLastSuccess(string age) => T(
      de: $"Zuletzt erfolgreich: {age}",
      en: $"Last successful check: {age}",
      es: $"Última comprobación correcta: {age}");

  public static string DiagUpdateCheckStale => T(
      de: " – seit über zwei Wochen kein erfolgreicher Check",
      en: " – no successful check for over two weeks",
      es: " – no successful check for over two weeks");

  public static string DiagUpdateCheckDisabled => T(
      de: " (Prüfung beim Start ist deaktiviert)",
      en: " (check on startup is disabled)",
      es: " (check on startup is disabled)");

  public static string DiagWindowTitle => T(de: "YTM Presence Diagnose", en: "YTM Presence diagnostics", es: "YTM Presence diagnostics");
  public static string DiagHeading => T(de: "Diagnose", en: "Diagnostics", es: "Diagnostics");
  public static string DiagLabelProgress => T(de: "Fortschritt", en: "Progress", es: "Progress");
  public static string DiagLabelSecurity => T(de: "Sicherheit", en: "Security", es: "Seguridad");
  public static string DiagLabelSettings => T(de: "Einstellungen", en: "Settings", es: "Settings");
  public static string DiagLabelUpdateCheck => T(de: "Update-Check", en: "Update check", es: "Update check");
  public static string DiagLabelUpdated => T(de: "Aktualisiert", en: "Updated", es: "Updated");
  public static string DiagButtonCreateReport => T(de: "Bericht erstellen", en: "Create report", es: "Create report");

  public static string DiagCopied => T(de: "Diagnose kopiert.", en: "Diagnostics copied.", es: "Diagnostics copied.");
  public static string DiagCopyFailed => T(de: "Kopieren fehlgeschlagen.", en: "Copying failed.", es: "Copying failed.");

  public static string DiagReportCreated(string path) => T(
      de: $"Bericht erstellt: {path}",
      en: $"Report created: {path}",
      es: $"Report created: {path}");

  public static string DiagReportFailed(string message) => T(
      de: $"Bericht fehlgeschlagen: {message}",
      en: $"Report failed: {message}",
      es: $"Report failed: {message}");

  // UpdateDownloadWindow
  public static string UpdateWindowTitle => T(de: "YTM Presence Update", en: "YTM Presence update", es: "YTM Presence update");
  public static string UpdateHeading => T(de: "Update-Details", en: "Update details", es: "Detalles de la actualización");
  public static string LabelSetupFile => T(de: "Setup-Datei", en: "Setup file", es: "Setup file");
  public static string LabelTarget => T(de: "Ziel", en: "Target", es: "Target");
  public static string ButtonOpenRelease => T(de: "Release öffnen", en: "Open release", es: "Open release");
  public static string ButtonDownloadOnly => T(de: "Herunterladen", en: "Download", es: "Descargar");
  public static string ButtonInstall => T(de: "Installieren", en: "Install", es: "Instalar");
  public static string ButtonClose => T(de: "Schließen", en: "Close", es: "Close");

  public static string UpdateSummary(string version) => T(
      de: $"YTMPresence {version} ist verfügbar. Lade das Update herunter. Sobald die App die Signatur und die Prüfsumme bestätigt hat, kannst du es installieren.",
      en: $"YTMPresence {version} is available. Download the update first. You can install it once the app verifies its signature and checksum.",
      es: $"YTMPresence {version} está disponible. Descarga la actualización. Podrás instalarla cuando la aplicación verifique la firma y la suma de comprobación.");

  public static string UpdateNoSigningKey => T(
      de: "Dieser App fehlt der öffentliche Schlüssel zur Signaturprüfung. Download und Installation in der App sind deaktiviert.",
      en: "This app has no public key to verify update signatures. In-app downloads and installation are disabled.",
      es: "Falta la clave pública para verificar la firma. La descarga y la instalación en la aplicación están desactivadas.");

  public static string UpdateNoSetupAsset => T(
      de: "Dieses Release enthält kein Setup-Asset. Öffne stattdessen die Release-Seite.",
      en: "This release does not contain a setup asset. Open the release page instead.",
      es: "This release does not contain a setup asset. Open the release page instead.");

  public static string UpdateNoChecksumsAsset => T(
      de: "Dieses Release enthält keine SHA256SUMS.txt. Das Setup wird nicht heruntergeladen oder gestartet.",
      en: "This release has no SHA256SUMS.txt. The setup will not be downloaded or started.",
      es: "This release has no SHA256SUMS.txt. The setup will not be downloaded or started.");

  public static string UpdateStatusPreparing => T(
      de: "Download wird vorbereitet…",
      en: "Preparing download…",
      es: "Preparing download…");

  public static string UpdateStatusVerified => T(
      de: "Signatur und Prüfsumme bestätigt. Du kannst das Update jetzt installieren.",
      en: "Signature and checksum verified. You can now install the update.",
      es: "Firma y suma de comprobación verificadas. Ya puedes instalar la actualización.");

  public static string UpdateStatusStartingSetup => T(
      de: "Signatur und Datei werden vor dem Start erneut geprüft…",
      en: "Rechecking the signature and file before launch…",
      es: "Verificando de nuevo la firma y el archivo antes de iniciar la instalación…");

  public static string UpdateStatusSetupStarted => T(
      de: "Setup wurde gestartet. YTM Presence beendet sich jetzt; folge den Installationsschritten.",
      en: "The setup was started. YTM Presence will now exit; follow the installation steps.",
      es: "The setup was started. YTM Presence will now exit; follow the installation steps.");

  public static string UpdateStatusCancelled => T(
      de: "Update abgebrochen.",
      en: "Update cancelled.",
      es: "Actualización cancelada.");

  public static string UpdateVerificationFailed => T(
      de: "Die Update-Prüfung ist fehlgeschlagen. Die Installation wurde blockiert.",
      en: "The update failed verification. Installation was blocked.",
      es: "La verificación de la actualización falló. Se bloqueó la instalación.");

  public static string UpdateDownloadFailed => T(
      de: "Der Download ist fehlgeschlagen. Prüfe deine Verbindung und den freien Speicherplatz.",
      en: "Download failed. Check your connection and free disk space.",
      es: "La descarga falló. Comprueba la conexión y el espacio disponible.");

  public static string UpdateLaunchFailed => T(
      de: "Das Setup konnte nicht starten. Lade das Update erneut herunter und versuche es noch einmal.",
      en: "Setup could not start. Download the update again and retry.",
      es: "No se pudo iniciar el instalador. Vuelve a descargar la actualización e inténtalo de nuevo.");

  public static string UpdateOpenReleaseFailed => T(
      de: "Release-Seite konnte nicht geöffnet werden.",
      en: "The release page could not be opened.",
      es: "The release page could not be opened.");

  public static string UpdateProgressWithTotal(double percent, string done, string total) => T(
      de: $"{percent:0}% · {done} von {total}",
      en: $"{percent:0}% · {done} of {total}",
      es: $"{percent:0}% · {done} of {total}");

  public static string UpdateProgressPlain(string done) => T(
      de: $"{done} heruntergeladen",
      en: $"{done} downloaded",
      es: $"{done} downloaded");

  public static string UpdateProgressComplete(string size) => T(
      de: $"Download abgeschlossen: {size}",
      en: $"Download complete: {size}",
      es: $"Download complete: {size}");

  private static string T(string de, string en, string es)
  {
    return Lang switch
    {
      "de" => de,
      "es" => es,
      _ => en
    };
  }
}
