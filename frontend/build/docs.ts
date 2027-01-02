import { readFileSync } from "node:fs";
import { join } from "node:path";
import { Marked, type Tokens } from "marked";
import type { Plugin } from "vite";

/** Los documentos que se leen dentro de la aplicación, en el orden en que se enseñan. */
export const DOCUMENTS = [
  ["manual", "MANUAL.md"],
  ["primera-conexion", "PRIMERA_CONEXION.md"],
  ["primera-conexion-skoda", "PRIMERA_CONEXION_SKODA.md"],
  ["solo-lectura", "SOLO_LECTURA.md"],
  ["verificacion", "VERIFICACION.md"],
  ["datos", "DATOS.md"],
  ["decisiones", "DECISIONES.md"],
  ["borrado", "ESCRITURAS.md"],
] as const;

export interface Document {
  id: string;
  title: string;
  html: string;
}

/** El mismo identificador que pone GitHub a un título, para que valgan los enlaces de los documentos. */
export function slug(text: string): string {
  return text.toLowerCase().replace(/[^\p{L}\p{N}\s-]/gu, "").trim().replace(/\s/g, "-");
}

const plain = (html: string) => html.replace(/<[^>]+>/g, "").replace(/&quot;/g, '"').replace(/&#39;/g, "'").replace(/&amp;/g, "&");

/** Un documento de <c>docs/</c> en HTML, con sus enlaces dentro de la aplicación. */
export function convert(id: string, markdown: string): Document {
  let title = id;
  const marked = new Marked({
    renderer: {
      heading({ tokens, depth }: Tokens.Heading) {
        const text = this.parser.parseInline(tokens);
        if (depth === 1) {
          title = plain(text);
          return "";
        }
        // Bajo el título de la página, que es de segundo nivel.
        return `<h${depth + 1} id="${slug(plain(text))}">${text}</h${depth + 1}>\n`;
      },
      link({ href, tokens }: Tokens.Link) {
        const text = this.parser.parseInline(tokens);
        // En la aplicación no hay ficheros que abrir: el enlace dice qué se va a leer.
        if (/\.md$/.test(text)) throw new Error(`${id}: el enlace a ${href} tiene que decir de qué trata, no el nombre del fichero.`);
        if (/^https?:/.test(href)) return `<a href="${href}" target="_blank" rel="noreferrer">${text}</a>`;
        const [file, anchor] = href.split("#");
        const target = file === "" ? id : DOCUMENTS.find(([, name]) => name === file)?.[0];
        if (!target) throw new Error(`${id}: el enlace «${href}» no lleva a ningún documento de la aplicación.`);
        return `<a href="#/ayuda/${[target, anchor].filter(Boolean).join("/")}">${text}</a>`;
      },
    },
  });
  const html = marked.parse(markdown, { async: false });
  return { id, title, html };
}

const MODULE = "virtual:documentos";

/** Convierte los documentos al compilar: la aplicación lleva el resultado y no el conversor. */
export function documents(folder: string): Plugin {
  return {
    name: "documentos",
    resolveId: (id) => (id === MODULE ? `\0${MODULE}` : null),
    load(id) {
      if (id !== `\0${MODULE}`) return null;
      const all = DOCUMENTS.map(([name, file]) => {
        this.addWatchFile(join(folder, file));
        return convert(name, readFileSync(join(folder, file), "utf8"));
      });
      return `export default ${JSON.stringify(all)};`;
    },
  };
}
