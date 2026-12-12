# MichiPey — Sistema de Diseño y Guía de Arquitectura UI (Contexto para Agentes de IA)

> **Propósito de este documento:** Proveer la fuente única de verdad visual, estructural y de código en **Flutter / Dart** para cualquier desarrollador o agente de IA que construya el frontend de **MichiPey**.

## 1. Identidad, Stack y Contexto del Producto

* **Nombre de la app:** MichiPey

* **Stack del Frontend:** **Flutter (Dart)** — todo el código generado debe ser 100% compatible con Dart moderno (null-safety) y Flutter estable.

* **Plataforma prioritaria:** **Android** (mercado principal en CDMX y México). Considerar ergonomía de una sola mano, áreas táctiles mínimas de `48dp`, *edge-to-edge* y barras de sistema Android (`SystemUiOverlayStyle`) coherentes con el fondo cálido.

* **Público objetivo:** Micronegocios, comercios locales y grupos de personas en la Ciudad de México.

* **Flujo principal:** Cobros digitales sin comisión mediante **CoDi** (API de **Pey**) con **códigos QR dinámicos**: uno por persona, vigencia de 20 minutos; la app deja de mostrarlo al pagarse o vencer. Las notificaciones *push* de CoDi **no** están en esta versión (ver `01-decisiones-tecnicas-frontend.md`, §1). La app nunca habla con Pey: todo pasa por el backend, que avisa los pagos en vivo por SSE.

* **Dirección estética:** Cálida, casera, artesanal y de barrio confiable. Inspirada en barro terracota, papel crema, café de olla y cerámica mexicana.

## 2. Restricciones Críticas de Diseño (Lectura Obligatoria)

1. **CERO "AI Slop" (Basura de IA) ni diseños genéricos:**

   * Queda estrictamente prohibido generar interfaces que luzcan como plantillas genéricas de IA: sin degradados neón/morados, sin tarjetas flotantes saturadas de sombras grises artificiales, sin exceso de emojis decorativos, sin *glassmorphism* gratuito y sin layouts repetitivos de "dashboard fintech genérico".

   * Cada pantalla debe sentirse pensada a mano, limpia, cálida, directa y útil para alguien cobrando en un local o dividiendo una cuenta en la mesa.

2. **NO usar la estética predeterminada de Material Design 3 ni colores bancarios corporativos:**

   * Prohibido usar azules corporativos fríos o el esquema de colores *seed* por defecto de Material Design 3.

   * De Material Design 3 **únicamente** se aprovecha la arquitectura técnica de Flutter (`ColorScheme`, roles `onPrimary`, `error`, `errorContainer`, etc.) inyectando nuestros propios colores artesanales.

3. **Prohibido hardcodear colores, fuentes o rutas de SVG en las pantallas:**

   * Ningún widget de UI debe contener `Color(0xFF...)`, nombres de fuentes en texto plano ni rutas `'assets/...'` escritas a mano. Todo debe consumirse desde `lib/constants/`.

## 3. Flujo de Trabajo con Wireframes (`docs/low-fidelity-wireframes/` y `docs/high-fidelity-wireframes/`)

Los wireframes viven en dos carpetas dentro de `michi-pey-app/docs/`:

* **`low-fidelity-wireframes/`**: wireframes de bajo nivel, sin colores ni decoración; únicamente el esqueleto (*backbone*) estructural.
* **`high-fidelity-wireframes/`**: los 8 flujos (`01` a `08`) ya vestidos con la identidad de MichiPey. El 10 de diciembre de 2026 se agregaron `06` (retomar cobros pendientes), `07` (avisos de cuenta y pausa en el teléfono) y `08` (aceptar términos); cada uno tiene un PDF de dos páginas con el tablero y sus decisiones de diseño. Son la referencia de qué pantallas existen y qué hace cada botón (la numeración `1.1`, `2.6`, etc. que usan los demás documentos sale de aquí). El 12 de diciembre de 2026 se corrigieron los flujos `01` a `08` para que digan lo mismo que el backend; la lista de pantallas está en `03-diferencias-contrato-front-back.md`, sección 6.

**Reglas para los agentes de IA al construir vistas:**

1. **Respetar el esqueleto:** Antes de programar cualquier pantalla, inspeccionar el wireframe correspondiente en `low-fidelity-wireframes/` y su versión en `high-fidelity-wireframes/`.

2. **Fidelidad estructural:** Mantener la jerarquía visual, el orden de los elementos, la distribución de acciones y los flujos definidos en el wireframe. **No inventar secciones, menús ni componentes innecesarios** que no estén en el esqueleto.

3. **Vestir el backbone con MichiPey:** Aplicar sobre esa estructura base los colores (`color_scheme.dart`), la tipografía (`fonts.dart`) y los íconos (`icons.dart`) definidos en este documento.

## 4. Arquitectura Obligatoria de Carpetas y Archivos (Flutter)

El árbol completo de carpetas de la app está en [`05-arquitectura-frontend.md`](05-arquitectura-frontend.md), sección 3; aquí solo aparece lo que exige el diseño.

El agente de IA **DEBE** respetar esta estructura de directorios y separar las configuraciones en **tres archivos independientes** dentro de `lib/constants/`:

```
michi-pey-app/
├── docs/
│   ├── low-fidelity-wireframes/     # Wireframes de bajo nivel (esqueleto de vistas)
│   └── high-fidelity-wireframes/    # Flujos 01 a 08 con la identidad visual
├── assets/
│   └── svg/                         # Todos los archivos .svg (NUNCA inline en código Dart)
│       └── michipey_logo.svg
├── lib/
│   ├── constants/
│   │   ├── color_scheme.dart        # Paleta, ColorScheme, ThemeExtension y ThemeData
│   │   ├── fonts.dart               # TextTheme y estilos tipográficos
│   │   └── icons.dart               # Rutas constantes a todos los SVGs en assets/
│   └── main.dart                    # Inyecta el tema desde color_scheme.dart y fonts.dart
└── pubspec.yaml

```

### Dependencias y declaración de assets en `pubspec.yaml`

Este bloque muestra solo lo que exige el sistema de diseño. La lista completa de dependencias y sus versiones se decide en `01-decisiones-tecnicas-frontend.md` (DF1–DF13); si hay diferencia, manda ese documento.

```
dependencies:
  flutter:
    sdk: flutter
  material_ui: ^1.13.0      # Material de Flutter: reemplaza a flutter/material.dart (obsoleto desde Flutter 3.47)
  google_fonts: ^9.0.0      # DF2 en 01-decisiones-tecnicas-frontend.md
  flutter_svg: ^2.6.0       # DF3 en 01-decisiones-tecnicas-frontend.md

flutter:
  uses-material-design: true
  assets:
    - assets/svg/

```

## 5. Paleta de Colores Oficial y `lib/constants/color_scheme.dart`

### 6 Colores Base

| Rol | Nombre | HEX | Dart (`Color`) | Uso Principal | 
| ----- | ----- | ----- | ----- | ----- | 
| **Primario** | Barro Terracota | `#C85A32` | `Color(0xFFC85A32)` | Botones principales (CTA), generar cobro y QR, íconos activos. | 
| **Secundario / Fondo** | Crema Horchata | `#FAF3E8` | `Color(0xFFFAF3E8)` | Fondo principal de pantallas (`scaffoldBackgroundColor` / `surface`). | 
| **Terciario / Texto** | Cacao Tostado | `#3B2820` | `Color(0xFF3B2820)` | Tipografía principal, montos, títulos y trazos. | 
| **Pendiente** | Miel Mostaza | `#E8A838` | `Color(0xFFE8A838)` | Estado "Pendiente de pago", contador del QR, avisos suaves. | 
| **Éxito** | Verde Salvia | `#4A7C59` | `Color(0xFF4A7C59)` | Estado "Pagado" confirmado por el backend (aviso SSE), cuentas liquidadas. | 
| **Error** | Rojo Ladrillo | `#A63A2B` | `Color(0xFFA63A2B)` | QR expirado, pago fallido, errores de red o validación. | 

### Implementación base: `lib/constants/color_scheme.dart`

```
import 'package:material_ui/material_ui.dart';
import 'fonts.dart';

/// Colores base y tokens semánticos de MichiPey.
abstract final class MichiColors {
  // 6 Colores Base
  static const Color primary = Color(0xFFC85A32);       // Barro Terracota
  static const Color secondary = Color(0xFFFAF3E8);     // Crema Horchata
  static const Color tertiary = Color(0xFF3B2820);      // Cacao Tostado
  static const Color warning = Color(0xFFE8A838);       // Miel Mostaza
  static const Color success = Color(0xFF4A7C59);       // Verde Salvia
  static const Color error = Color(0xFFA63A2B);         // Rojo Ladrillo

  // Superficies y contenedores cálidos
  static const Color surfaceContainerLow = Color(0xFFFFFBF5);
  static const Color surfaceContainer = Color(0xFFF2E7D5);
  static const Color surfaceContainerHigh = Color(0xFFE8D9C3);
  static const Color qrSurfacePureWhite = Color(0xFFFFFFFF); // Exclusivo para QR CoDi

  // Textos secundarios y bordes
  static const Color onSurfaceMuted = Color(0xFF6E584D);
  static const Color outline = Color(0xFFD6C4B0);

  // Contenedores semánticos (estructura inspirada en MD3)
  static const Color primaryContainer = Color(0xFFF7DFD4);
  static const Color onPrimaryContainer = Color(0xFF5C2310);

  static const Color warningContainer = Color(0xFFFDF0D5);
  static const Color onWarningContainer = Color(0xFF634208);

  static const Color successContainer = Color(0xFFDCECE0);
  static const Color onSuccessContainer = Color(0xFF1E3B27);

  static const Color errorContainer = Color(0xFFFADBD6);
  static const Color onErrorContainer = Color(0xFF5C180F);
}

/// Extensión de tema para estados propios de pagos (Pendiente y Éxito).
@immutable
class MichiStatusColors extends ThemeExtension<MichiStatusColors> {
  const MichiStatusColors({
    required this.warning,
    required this.onWarning,
    required this.warningContainer,
    required this.onWarningContainer,
    required this.success,
    required this.onSuccess,
    required this.successContainer,
    required this.onSuccessContainer,
  });

  final Color warning;
  final Color onWarning;
  final Color warningContainer;
  final Color onWarningContainer;
  final Color success;
  final Color onSuccess;
  final Color successContainer;
  final Color onSuccessContainer;

  static const MichiStatusColors light = MichiStatusColors(
    warning: MichiColors.warning,
    onWarning: MichiColors.tertiary,
    warningContainer: MichiColors.warningContainer,
    onWarningContainer: MichiColors.onWarningContainer,
    success: MichiColors.success,
    onSuccess: MichiColors.secondary,
    successContainer: MichiColors.successContainer,
    onSuccessContainer: MichiColors.onSuccessContainer,
  );

  @override
  MichiStatusColors copyWith({
    Color? warning,
    Color? onWarning,
    Color? warningContainer,
    Color? onWarningContainer,
    Color? success,
    Color? onSuccess,
    Color? successContainer,
    Color? onSuccessContainer,
  }) {
    return MichiStatusColors(
      warning: warning ?? this.warning,
      onWarning: onWarning ?? this.onWarning,
      warningContainer: warningContainer ?? this.warningContainer,
      onWarningContainer: onWarningContainer ?? this.onWarningContainer,
      success: success ?? this.success,
      onSuccess: onSuccess ?? this.onSuccess,
      successContainer: successContainer ?? this.successContainer,
      onSuccessContainer: onSuccessContainer ?? this.onSuccessContainer,
    );
  }

  @override
  MichiStatusColors lerp(ThemeExtension<MichiStatusColors>? other, double t) {
    if (other is! MichiStatusColors) return this;
    return MichiStatusColors(
      warning: Color.lerp(warning, other.warning, t)!,
      onWarning: Color.lerp(onWarning, other.onWarning, t)!,
      warningContainer: Color.lerp(warningContainer, other.warningContainer, t)!,
      onWarningContainer: Color.lerp(onWarningContainer, other.onWarningContainer, t)!,
      success: Color.lerp(success, other.success, t)!,
      onSuccess: Color.lerp(onSuccess, other.onSuccess, t)!,
      successContainer: Color.lerp(successContainer, other.successContainer, t)!,
      onSuccessContainer: Color.lerp(onSuccessContainer, other.onSuccessContainer, t)!,
    );
  }
}

/// ColorScheme y ThemeData principal para inyectar en main.dart.
abstract final class MichiTheme {
  static const ColorScheme colorScheme = ColorScheme(
    brightness: Brightness.light,
    primary: MichiColors.primary,
    onPrimary: MichiColors.secondary,
    primaryContainer: MichiColors.primaryContainer,
    onPrimaryContainer: MichiColors.onPrimaryContainer,
    secondary: MichiColors.warning,
    onSecondary: MichiColors.tertiary,
    secondaryContainer: MichiColors.warningContainer,
    onSecondaryContainer: MichiColors.onWarningContainer,
    tertiary: MichiColors.success,
    onTertiary: MichiColors.secondary,
    tertiaryContainer: MichiColors.successContainer,
    onTertiaryContainer: MichiColors.onSuccessContainer,
    error: MichiColors.error,
    onError: MichiColors.secondary,
    errorContainer: MichiColors.errorContainer,
    onErrorContainer: MichiColors.onErrorContainer,
    surface: MichiColors.secondary,
    onSurface: MichiColors.tertiary,
    onSurfaceVariant: MichiColors.onSurfaceMuted,
    surfaceContainerLow: MichiColors.surfaceContainerLow,
    surfaceContainer: MichiColors.surfaceContainer,
    surfaceContainerHigh: MichiColors.surfaceContainerHigh,
    outline: MichiColors.outline,
    outlineVariant: MichiColors.surfaceContainerHigh,
  );

  static ThemeData get lightTheme {
    return ThemeData(
      useMaterial3: true,
      colorScheme: colorScheme,
      scaffoldBackgroundColor: MichiColors.secondary,
      textTheme: MichiFonts.textTheme,
      extensions: const <ThemeExtension<dynamic>>[
        MichiStatusColors.light,
      ],
      appBarTheme: const AppBarTheme(
        backgroundColor: MichiColors.secondary,
        foregroundColor: MichiColors.tertiary,
        elevation: 0,
        scrolledUnderElevation: 0,
        centerTitle: false,
      ),
      elevatedButtonTheme: ElevatedButtonThemeData(
        style: ElevatedButton.styleFrom(
          backgroundColor: MichiColors.primary,
          foregroundColor: MichiColors.secondary,
          minimumSize: const Size(double.infinity, 52),
          elevation: 0,
          shape: RoundedRectangleBorder(
            borderRadius: BorderRadius.circular(14),
          ),
        ),
      ),
      cardTheme: CardThemeData(
        color: MichiColors.surfaceContainerLow,
        elevation: 0,
        shape: RoundedRectangleBorder(
          borderRadius: BorderRadius.circular(16),
          side: const BorderSide(color: MichiColors.outline, width: 1),
        ),
      ),
    );
  }
}

```

## 6. Sistema Tipográfico y `lib/constants/fonts.dart`

Se definen **4 fuentes complementarias** (disponibles en Google Fonts) con roles estrictos:

| Nivel | Fuente | Pesos | Uso en Flutter | 
| ----- | ----- | ----- | ----- | 
| **1. Títulos y Marca (Display)** | **Fredoka** | `w500`, `w600` | Nombre "MichiPey", títulos principales (`display*`, `headlineLarge`). | 
| **2. Subtítulos y UI** | **Plus Jakarta Sans** | `w600`, `w700` | Subtítulos (`title*`, `headlineMedium`), nombres de participantes, etiquetas de botones. | 
| **3. Texto General** | **Nunito** | `w400`, `w500`, `w600` | Cuerpo de texto (`body*`), conceptos de cobro, avisos en pantalla, ayudas. | 
| **4. Montos y Temporizadores** | **JetBrains Mono** | `w500`, `w600` | Cantidades en `$ MXN`, cuenta regresiva del QR (`19:45`), folios CoDi. **Usar `FontFeature.tabularFigures()`**. | 

### Implementación base: `lib/constants/fonts.dart`

```
import 'dart:ui';
import 'package:material_ui/material_ui.dart';
import 'package:google_fonts/google_fonts.dart';
import 'color_scheme.dart';

/// Sistema tipográfico de MichiPey para inyectar en ThemeData.
abstract final class MichiFonts {
  static TextTheme get textTheme => TextTheme(
        // Títulos y Marca (Fredoka)
        displaySmall: GoogleFonts.fredoka(
          fontSize: 30,
          fontWeight: FontWeight.w600,
          height: 1.2,
          color: MichiColors.tertiary,
        ),
        headlineLarge: GoogleFonts.fredoka(
          fontSize: 26,
          fontWeight: FontWeight.w600,
          height: 1.2,
          color: MichiColors.tertiary,
        ),

        // Subtítulos y UI (Plus Jakarta Sans)
        headlineMedium: GoogleFonts.plusJakartaSans(
          fontSize: 20,
          fontWeight: FontWeight.w700,
          height: 1.3,
          color: MichiColors.tertiary,
        ),
        titleLarge: GoogleFonts.plusJakartaSans(
          fontSize: 18,
          fontWeight: FontWeight.w700,
          height: 1.3,
          color: MichiColors.tertiary,
        ),
        titleMedium: GoogleFonts.plusJakartaSans(
          fontSize: 16,
          fontWeight: FontWeight.w600,
          height: 1.35,
          color: MichiColors.tertiary,
        ),
        labelLarge: GoogleFonts.plusJakartaSans(
          fontSize: 15,
          fontWeight: FontWeight.w700,
          height: 1.2,
          color: MichiColors.tertiary,
        ),

        // Texto General (Nunito)
        bodyLarge: GoogleFonts.nunito(
          fontSize: 16,
          fontWeight: FontWeight.w500,
          height: 1.5,
          color: MichiColors.tertiary,
        ),
        bodyMedium: GoogleFonts.nunito(
          fontSize: 14,
          fontWeight: FontWeight.w500,
          height: 1.5,
          color: MichiColors.tertiary,
        ),
        bodySmall: GoogleFonts.nunito(
          fontSize: 13,
          fontWeight: FontWeight.w600,
          height: 1.35,
          color: MichiColors.onSurfaceMuted,
        ),
      );

  /// Estilo dedicado para montos monetarios ($ MXN) sin saltos visuales.
  static TextStyle amount({
    double fontSize = 28,
    Color color = MichiColors.tertiary,
  }) {
    return GoogleFonts.jetBrainsMono(
      fontSize: fontSize,
      fontWeight: FontWeight.w600,
      color: color,
      fontFeatures: const [FontFeature.tabularFigures()],
    );
  }

  /// Estilo dedicado para cuentas regresivas de QR (ej. 19:45) y folios CoDi.
  static TextStyle timer({
    double fontSize = 14,
    Color color = MichiColors.onWarningContainer,
  }) {
    return GoogleFonts.jetBrainsMono(
      fontSize: fontSize,
      fontWeight: FontWeight.w500,
      color: color,
      fontFeatures: const [FontFeature.tabularFigures()],
    );
  }
}

```

## 7. Gestión de SVGs e Íconos: `lib/constants/icons.dart`

* **Regla estricta:** Todos los archivos `.svg` deben vivir dentro de `assets/svg/`. Nunca escribir código SVG *inline* dentro de widgets ni usar rutas literales dispersas en la app.

* Todas las rutas deben centralizarse como constantes en **`lib/constants/icons.dart`** y renderizarse con `flutter_svg`.

### Implementación base: `lib/constants/icons.dart`

```
/// Rutas constantes a todos los recursos SVG de MichiPey.
/// Ninguna pantalla debe hardcodear rutas de assets directamente.
abstract final class MichiIcons {
  static const String _basePath = 'assets/svg';

  // Marca
  static const String logo = '$_basePath/michipey_logo.svg';

  // Agregar aquí futuros íconos SVG conforme se diseñen en assets/svg/
  // static const String qrCode = '$_basePath/ic_qr_code.svg';
}

```

### Ejemplo de uso correcto en UI

```
SvgPicture.asset(
  MichiIcons.logo,
  width: 48,
  height: 48,
  semanticsLabel: 'Logo de MichiPey',
);

```

## 8. Inyección en `lib/main.dart`

Tanto `color_scheme.dart` como `fonts.dart` se inyectan de forma centralizada en `MaterialApp`:

```
import 'package:material_ui/material_ui.dart';
import 'package:flutter/services.dart';
import 'constants/color_scheme.dart';

void main() {
  WidgetsFlutterBinding.ensureInitialized();

  // Estilo de barra de estado en Android acorde al fondo Crema Horchata
  SystemChrome.setSystemUIOverlayStyle(
    const SystemUiOverlayStyle(
      statusBarColor: Colors.transparent,
      statusBarIconBrightness: Brightness.dark,
      systemNavigationBarColor: MichiColors.secondary,
      systemNavigationBarIconBrightness: Brightness.dark,
    ),
  );

  runApp(const MichiPeyApp());
}

class MichiPeyApp extends StatelessWidget {
  const MichiPeyApp({super.key});

  @override
  Widget build(BuildContext context) {
    return MaterialApp(
      title: 'MichiPey',
      debugShowCheckedModeBanner: false,
      theme: MichiTheme.lightTheme, // Ya incluye colorScheme y MichiFonts.textTheme
      home: const SizedBox.shrink(), // Reemplazar por la pantalla inicial según docs/high-fidelity-wireframes/
    );
  }
}

```

## 9. Directrices UX/UI Específicas del Flujo de Pagos (Pey / CoDi)

1. **El QR es el cobro:** En las pantallas de cobro, la acción principal (`MichiColors.primary`) es **generar o mostrar el QR CoDi** de la persona. No hay envío por notificación *push* en esta versión.

2. **Contenedor del QR CoDi:** El código QR debe renderizarse **siempre** sobre un contenedor con `MichiColors.qrSurfacePureWhite` (`#FFFFFF`), `padding` generoso (`16`–`24dp`) y bordes redondeados (`16`–`20dp`) para asegurar lectura instantánea por cualquier app bancaria en Android. **Sin logotipo encima del QR.**

3. **Actualización en vivo (avisos SSE del backend):** Pey avisa al backend por webhook y el backend avisa a la app por SSE (`11-consumo-api-frontend.md` del backend, §7). Un pago **solo** se marca como pagado cuando lo confirma el backend:

   * **Pendiente:** Badge con `warningContainer` y texto `onWarningContainer` + temporizador con `MichiFonts.timer()`.

   * **Pagado:** Transición suave a `successContainer` e ícono `success`. El QR se destruye de la vista inmediatamente al confirmarse el pago.

   * **Expirado / Error:** Contenedor `errorContainer`, texto `error` y botón directo para generar un QR nuevo **para la misma persona**. Pey no avisa de pagos rechazados: el personal abre esta pantalla con "¿No pasó el pago?" (`2.11`).

   * **Sin estado "Validando pago":** mientras no llegue la confirmación, la pantalla dice "Esperando pago…".

   * **Pago por revisar:** contenedor `warningContainer`; nombre, monto recibido y monto esperado, nunca un `id` (`6.10–6.12`).

4. **Contraste y legibilidad bajo el sol (micronegocios):** Nunca colocar texto en `MichiColors.warning` (`#E8A838`) sobre `MichiColors.secondary` (`#FAF3E8`). Usar siempre `MichiColors.tertiary` (`#3B2820`) o `MichiColors.onWarningContainer` (`#634208`).
