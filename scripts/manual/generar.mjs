// Genera docs/manual/Manual_Consultorio.docx desde los Markdown de docs/manual (00 a 14).
// Uso: npm run manual
//
// En el .docx: partes = Título 1, capítulos = Título 2, pantallas = Título 3, tareas = Título 4. El índice toma los
// tres primeros. Si hay Microsoft Word en el equipo, se usa para poner los números de página del índice y contar las
// páginas (indice.ps1). Sin Word, el documento queda marcado para que el índice se actualice al abrirlo.
import { spawnSync } from "node:child_process";
import fs from "node:fs";
import path from "node:path";
import { fileURLToPath } from "node:url";
import {
  AlignmentType, BorderStyle, Document, Footer, Header, HeadingLevel, LevelFormat, Packer, PageNumber, Paragraph,
  ShadingType, Table, TableCell, TableOfContents, TableRow, TextRun, VerticalAlign, WidthType,
} from "docx";
import { marked } from "marked";

const AQUI = path.dirname(fileURLToPath(import.meta.url));
const CARPETA = path.resolve(AQUI, "../../docs/manual");
const SALIDA = path.join(CARPETA, "Manual_Consultorio.docx");

const FUENTE = "Calibri";
const PRIMARIO = "1F5F8B";
const SECUNDARIO = "21807A";
const GRIS = "5F6B76";
const ANCHO = 9360; // Carta con márgenes de 1 pulgada, en twips
const CAPTURA = /^\[Captura: (.+)\]$/;
const PARTE = /^<!-- parte: (.+?) -->/;

let listas = 0; // cada lista numerada usa su propia instancia para empezar en 1

// ---------- Texto en línea ----------
function enLinea(tokens = [], estilo = {}) {
  return tokens.flatMap((t) => {
    if (t.type === "strong") return enLinea(t.tokens, { ...estilo, bold: true });
    if (t.type === "em") return enLinea(t.tokens, { ...estilo, italics: true });
    if (t.type === "link") return enLinea(t.tokens, estilo);
    if (t.type === "br") return [new TextRun({ break: 1 })];
    if (t.type === "text" && t.tokens) return enLinea(t.tokens, estilo);
    if (t.type === "text" || t.type === "escape" || t.type === "codespan")
      return [new TextRun({ text: t.text.replace(/\s*\n\s*/g, " "), ...estilo })];
    throw new Error(`Markdown no soportado en una línea: ${t.type} (${t.raw})`);
  });
}

// ---------- Bloques ----------
function captura(texto) {
  const borde = { style: BorderStyle.DASHED, size: 6, color: "9AA7B2", space: 8 };
  return new Paragraph({
    alignment: AlignmentType.CENTER,
    spacing: { before: 200, after: 240 },
    indent: { left: 200, right: 200 },
    border: { top: borde, bottom: borde, left: borde, right: borde },
    shading: { type: ShadingType.CLEAR, fill: "F5F7F9" },
    children: [new TextRun({ text: `[Captura: ${texto}]`, italics: true, color: GRIS })],
  });
}

// Anchos según el largo del contenido, con un mínimo por columna para que ninguna quede muy angosta.
function anchos(tabla) {
  const filas = [tabla.header, ...tabla.rows];
  const n = tabla.header.length;
  const pesos = Array.from({ length: n }, (_, c) => {
    const largos = filas.map((f) => f[c].text.length);
    return Math.sqrt(Math.max(...largos, 8));
  });
  const minimo = n <= 2 ? 0.3 : 0.18;
  const total = pesos.reduce((a, b) => a + b, 0);
  const partes = pesos.map((p, c) => Math.max(p / total, n > 3 && c === 0 ? 0.36 : minimo));
  const suma = partes.reduce((a, b) => a + b, 0);
  const r = partes.map((p) => Math.floor((p / suma) * ANCHO));
  r[n - 1] += ANCHO - r.reduce((a, b) => a + b, 0);
  return r;
}

function tabla(t) {
  const w = anchos(t);
  const corta = t.rows.length <= 8; // una tabla corta no se parte entre páginas
  const linea = { style: BorderStyle.SINGLE, size: 4, color: "C9D2DA" };
  const bordes = { top: linea, bottom: linea, left: linea, right: linea };
  const fila = (celdas, { encabezado = false, par = false, unida = false } = {}) =>
    new TableRow({
      tableHeader: encabezado,
      cantSplit: true,
      children: celdas.map(
        (c, i) =>
          new TableCell({
            width: { size: w[i], type: WidthType.DXA },
            borders: bordes,
            verticalAlign: VerticalAlign.CENTER,
            margins: { top: 70, bottom: 70, left: 110, right: 110 },
            shading: { type: ShadingType.CLEAR, fill: encabezado ? PRIMARIO : par ? "F5F8FA" : "FFFFFF" },
            children: [
              new Paragraph({
                style: "Celda",
                keepNext: encabezado || unida,
                children: enLinea(c.tokens, encabezado ? { bold: true, color: "FFFFFF" } : {}),
              }),
            ],
          }),
      ),
    });
  return [
    new Table({
      width: { size: ANCHO, type: WidthType.DXA },
      columnWidths: w,
      rows: [fila(t.header, { encabezado: true }), ...t.rows.map((f, i) => fila(f, { par: i % 2 === 1, unida: corta && i < t.rows.length - 1 }))],
    }),
    new Paragraph({ spacing: { before: 0, after: 120 }, children: [] }),
  ];
}

function lista(t) {
  const instance = ++listas;
  return t.items.map((item, i) => {
    const otros = item.tokens.filter((x) => !["text", "paragraph", "space"].includes(x.type));
    if (otros.length) throw new Error(`Lista con contenido no soportado: ${item.raw}`);
    return new Paragraph({
      style: "ListParagraph",
      spacing: i === t.items.length - 1 ? { after: 150 } : undefined,
      numbering: { reference: t.ordered ? "pasos" : "vinetas", level: 0, instance },
      children: item.tokens.flatMap((x) => enLinea(x.tokens ?? [x])),
    });
  });
}

function nota(t) {
  return t.tokens
    .filter((x) => x.type !== "space")
    .map(
      (p) =>
        new Paragraph({
          keepLines: true,
          spacing: { before: 160, after: 200 },
          indent: { left: 200, right: 120 },
          border: { left: { style: BorderStyle.SINGLE, size: 24, color: SECUNDARIO, space: 10 } },
          shading: { type: ShadingType.CLEAR, fill: "EAF5F3" },
          children: enLinea(p.tokens),
        }),
    );
}

const NIVELES = { 1: HeadingLevel.HEADING_1, 2: HeadingLevel.HEADING_2, 3: HeadingLevel.HEADING_3, 4: HeadingLevel.HEADING_4 };
const titulo = (tokens, nivel, pageBreakBefore = false) =>
  new Paragraph({ heading: NIVELES[nivel], pageBreakBefore, children: enLinea(tokens) });

// nivelDe: convierte el nivel del Markdown en el del documento.
function bloques(tokens, nivelDe) {
  return tokens.flatMap((t) => {
    switch (t.type) {
      case "space":
        return [];
      case "html":
        if (/^<!--[\s\S]*-->\s*$/.test(t.raw)) return [];
        throw new Error(`HTML no soportado: ${t.raw}`);
      case "heading": {
        const { nivel, salto } = nivelDe(t);
        return [titulo(t.tokens, nivel, salto)];
      }
      case "paragraph": {
        const c = t.text.match(CAPTURA);
        return [c ? captura(c[1]) : new Paragraph({ keepNext: /:\**$/.test(t.text), children: enLinea(t.tokens) })];
      }
      case "list":
        return lista(t);
      case "table":
        return tabla(t);
      case "blockquote":
        return nota(t);
      default:
        throw new Error(`Markdown no soportado: ${t.type}`);
    }
  });
}

// ---------- Portada, índice y capítulos ----------
const leer = (archivo) => fs.readFileSync(path.join(CARPETA, archivo), "utf8").replace(/\r\n/g, "\n");

function portada(md) {
  const [t, ...resto] = marked.lexer(md).filter((x) => x.type === "heading" || x.type === "paragraph");
  return [
    new Paragraph({ heading: HeadingLevel.TITLE, children: enLinea(t.tokens) }),
    ...resto.map((p, i) => new Paragraph({ style: i === 0 ? "Subtitle" : "PortadaDato", children: enLinea(p.tokens) })),
  ];
}

function capitulo(archivo) {
  const md = leer(archivo);
  const parte = md.match(PARTE)?.[1];
  const salida = parte
    ? [new Paragraph({ heading: HeadingLevel.HEADING_1, pageBreakBefore: true, children: [new TextRun(parte)] })]
    : [];
  return salida.concat(
    bloques(marked.lexer(md), (t) => ({ nivel: Math.min(t.depth + 1, 4), salto: t.depth === 1 && !parte })),
  );
}

function documento(actualizarAlAbrir) {
  listas = 0;
  const [mdPortada, mdGuia] = leer("00-indice.md").split("<!-- fin de la portada -->");
  const guia = mdGuia.split(/^## Contenido$/m)[0]; // la lista de capítulos la reemplaza el índice de Word
  const capitulos = fs.readdirSync(CARPETA).filter((f) => /^(0[1-9]|1\d)-.+\.md$/.test(f)).sort();

  const estiloTitulo = (size, color, before, after) => ({
    run: { font: FUENTE, size, bold: true, color },
    paragraph: { spacing: { before, after }, keepNext: true, keepLines: true },
  });
  const nivelLista = (format, text) => [
    { level: 0, format, text, alignment: AlignmentType.LEFT, style: { paragraph: { indent: { left: 560, hanging: 360 } } } },
  ];

  return new Document({
    title: "Manual de uso del sistema del consultorio",
    creator: "Consultorio",
    description: "Manual para los usuarios del consultorio",
    features: { updateFields: actualizarAlAbrir },
    styles: {
      default: {
        document: { run: { font: FUENTE, size: 22, language: { value: "es-HN" } }, paragraph: { spacing: { after: 140, line: 276 } } },
        title: { run: { font: FUENTE, size: 76, bold: true, color: PRIMARIO }, paragraph: { spacing: { before: 4200, after: 160 }, keepNext: true } },
        heading1: estiloTitulo(26, SECUNDARIO, 0, 60),
        heading2: {
          run: { font: FUENTE, size: 42, bold: true, color: PRIMARIO },
          paragraph: {
            spacing: { before: 0, after: 260 },
            keepNext: true,
            border: { bottom: { style: BorderStyle.SINGLE, size: 10, color: PRIMARIO, space: 6 } },
          },
        },
        heading3: estiloTitulo(30, PRIMARIO, 380, 120),
        heading4: estiloTitulo(24, SECUNDARIO, 260, 80),
        listParagraph: { run: { font: FUENTE, size: 22 }, paragraph: { spacing: { before: 0, after: 70, line: 276 } } },
      },
      paragraphStyles: [
        { id: "Subtitle", name: "Subtitle", basedOn: "Normal", run: { size: 32, color: GRIS }, paragraph: { spacing: { after: 400 } } },
        { id: "PortadaDato", name: "Portada dato", basedOn: "Normal", run: { size: 24, color: GRIS } },
        { id: "IndiceTitulo", name: "Indice titulo", basedOn: "Normal", run: { size: 42, bold: true, color: PRIMARIO }, paragraph: { spacing: { after: 240 } } },
        { id: "Celda", name: "Celda", basedOn: "Normal", run: { size: 20 }, paragraph: { spacing: { before: 0, after: 0, line: 252 } } },
        { id: "TOC1", name: "toc 1", basedOn: "Normal", run: { bold: true, color: SECUNDARIO }, paragraph: { spacing: { before: 160, after: 40 } } },
        { id: "TOC2", name: "toc 2", basedOn: "Normal", run: { bold: true }, paragraph: { indent: { left: 220 }, spacing: { before: 60, after: 20 } } },
        { id: "TOC3", name: "toc 3", basedOn: "Normal", run: { size: 20 }, paragraph: { indent: { left: 480 }, spacing: { after: 0, line: 252 } } },
      ],
    },
    numbering: {
      config: [
        { reference: "pasos", levels: nivelLista(LevelFormat.DECIMAL, "%1.") },
        { reference: "vinetas", levels: nivelLista(LevelFormat.BULLET, "•") },
      ],
    },
    sections: [
      {
        properties: {
          titlePage: true, // la portada no lleva encabezado ni número
          page: { size: { width: 12240, height: 15840 }, margin: { top: 1440, bottom: 1300, left: 1440, right: 1440 } },
        },
        headers: {
          first: new Header({ children: [new Paragraph({ children: [] })] }),
          default: new Header({
            children: [
              new Paragraph({ alignment: AlignmentType.RIGHT, children: [new TextRun({ text: "Manual de uso", size: 18, color: GRIS })] }),
            ],
          }),
        },
        footers: {
          first: new Footer({ children: [new Paragraph({ children: [] })] }),
          default: new Footer({
            children: [
              new Paragraph({
                alignment: AlignmentType.CENTER,
                children: [
                  new TextRun({ children: ["Página ", PageNumber.CURRENT, " de ", PageNumber.TOTAL_PAGES], size: 18, color: GRIS }),
                ],
              }),
            ],
          }),
        },
        children: [
          ...portada(mdPortada),
          new Paragraph({ style: "IndiceTitulo", pageBreakBefore: true, children: [new TextRun("Índice")] }),
          new TableOfContents("Índice", { hyperlink: true, headingStyleRange: "1-3" }),
          ...bloques(marked.lexer(guia), (t) => (t.depth === 2 ? { nivel: 2, salto: true } : { nivel: 4, salto: false })),
          ...capitulos.flatMap(capitulo),
        ],
      },
    ],
  });
}

async function guardar(actualizarAlAbrir) {
  const datos = await Packer.toBuffer(documento(actualizarAlAbrir));
  try {
    fs.writeFileSync(SALIDA, datos);
  } catch (e) {
    if (e.code !== "EBUSY" && e.code !== "EPERM") throw e;
    console.error("No se pudo escribir Manual_Consultorio.docx: ciérrelo en Word e intente de nuevo.");
    process.exit(1);
  }
}

await guardar(false);
const word =
  process.platform === "win32"
    ? spawnSync(
        "powershell.exe",
        ["-NoProfile", "-NonInteractive", "-ExecutionPolicy", "Bypass", "-File", path.join(AQUI, "indice.ps1"), SALIDA],
        { encoding: "utf8", timeout: 180_000 },
      )
    : null;
const paginas = word?.status === 0 ? word.stdout.match(/PAGINAS=(\d+)/)?.[1] : null;

if (paginas) {
  console.log(`Listo: ${path.relative(process.cwd(), SALIDA)} (${paginas} páginas)`);
} else {
  await guardar(true);
  console.log(`Listo: ${path.relative(process.cwd(), SALIDA)}`);
  console.log("No se pudo usar Word para el índice. Al abrir el documento, acepte actualizar los campos.");
}
