/** Los documentos de <c>docs/</c>, convertidos a HTML al compilar (build/docs.ts). */
declare module "virtual:documentos" {
  const documents: { id: string; title: string; html: string }[];
  export default documents;
}
