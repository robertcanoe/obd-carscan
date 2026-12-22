import type { Inventory, ModuleDetail } from "../api/types";
import { Notice, Tag } from "../components/Badges";
import { FaultCard } from "../components/FaultCard";
import { Icon } from "../components/Icon";
import { ModuleTile } from "../components/ModuleTile";
import { ClearFaults } from "../components/operations/ClearFaults";
import { ScanControls } from "../components/ScanControls";
import { moduleAppearance, presence } from "../components/status";
import { Described } from "../components/Words";
import { hex, when } from "../lib/format";
import { href } from "../lib/router";
import { useResource } from "../state/useResource";

export function Centralitas() {
  const { data, error } = useResource<Inventory>("/api/modules");
  if (error) return <Notice tone="text-high">{error}</Notice>;
  if (!data) return <p className="text-muted">Cargando…</p>;
  return (
    <section className="flex flex-col gap-3" aria-labelledby="centralitas">
      <div className="flex flex-wrap items-center justify-between gap-3">
        <h2 id="centralitas" className="text-xl font-bold">
          Centralitas
        </h2>
        <ScanControls />
      </div>
      <div className="grid gap-3 sm:grid-cols-2 lg:grid-cols-3 xl:grid-cols-4">
        {data.modules.map((module) => (
          <ModuleTile key={module.address} module={module} detailed />
        ))}
      </div>
    </section>
  );
}

function Identification({ detail }: { detail: ModuleDetail }) {
  const id = detail.identification;
  const rows: [string, string][] = id
    ? [
        ["Número de pieza", id.partNumber ?? "no disponible"],
        ["Variante", detail.summary.identified ? (detail.summary.sgbd ?? "—") : "no identificado"],
        ["Fecha de fabricación", id.productionDate ? new Date(id.productionDate).toLocaleDateString("es-ES") : "no disponible"],
        ["Versión de hardware", String(id.hardwareVersion)],
        ["Índice de codificación", String(id.codingIndex)],
        ["Índice de variante", String(id.variantIndex)],
        ["Familia", id.family ?? "no disponible"],
        ["Proveedor", String(id.supplier)],
        ["Software", id.softwareVersions.join(", ") || "no disponible"],
      ]
    : [];
  return (
    <section className="card" aria-labelledby="identificacion">
      <h3 id="identificacion" className="label mb-2">
        Identificación
      </h3>
      {id ? (
        <dl className="grid grid-cols-2 gap-x-4 gap-y-2 text-sm sm:grid-cols-3">
          {rows.map(([term, value]) => (
            <div key={term}>
              <dt className="text-muted">{term}</dt>
              <dd className="font-medium">{value}</dd>
            </div>
          ))}
        </dl>
      ) : (
        <p className="text-sm text-muted">No disponible.</p>
      )}
      {detail.summary.immature && (
        <Notice>
          La definición de esta variante en la base de datos es provisional: las averías se muestran tal como llegan.
        </Notice>
      )}
      {detail.rawIdentification && (
        <details className="mt-2 text-xs text-muted">
          <summary className="cursor-pointer">Bytes recibidos</summary>
          <code className="break-all">{detail.rawIdentification}</code>
        </details>
      )}
    </section>
  );
}

function Faults({ detail }: { detail: ModuleDetail }) {
  const { summary } = detail;
  if (summary.state === "not_scanned") return <p className="card">Aún no escaneado.</p>;
  if (summary.state === "no_response") {
    return (
      <div className="card">
        <Notice>No ha contestado{summary.problem ? `: ${summary.problem}` : "."}</Notice>
        {summary.lastAnswered && <p className="text-sm text-muted">Contestó por última vez {when(summary.lastAnswered)}.</p>}
      </div>
    );
  }

  if (detail.faults === null) {
    return (
      <div className="card">
        <Notice>No se pudieron leer sus averías{detail.faultsProblem ? `: ${detail.faultsProblem}` : "."}</Notice>
      </div>
    );
  }

  if (detail.faults.length === 0) {
    return (
      <p className="card flex items-center gap-2 text-ok">
        <Icon name="check" /> Sin averías · leído {when(summary.readAt)}
      </p>
    );
  }

  return (
    <>
      {detail.faultsProblem && <Notice>{detail.faultsProblem}</Notice>}
      {detail.faults.map((fault) => (
        <FaultCard key={fault.code} fault={fault} engine={summary.address === 0x12} />
      ))}
    </>
  );
}

export function Centralita({ address }: { address: string }) {
  const { data, error } = useResource<ModuleDetail>(`/api/modules/${address}`);
  if (error) return <Notice tone="text-high">{error}</Notice>;
  if (!data) return <p className="text-muted">Cargando…</p>;

  const { summary } = data;
  const look = moduleAppearance(summary);
  return (
    <div className="flex flex-col gap-4">
      <a className="text-sm text-muted underline" href={href("centralitas")}>
        ← Todas las centralitas
      </a>
      <div className="flex flex-wrap items-baseline justify-between gap-3">
        <h2 className="text-xl font-bold">
          {summary.shortName} <span className="text-base font-normal text-muted">{summary.name} · {hex(summary.address)}</span>
        </h2>
        <ScanControls modules={[hex(summary.address)]} label="Leer este módulo" />
      </div>
      <p className={`flex items-center gap-2 font-medium ${look.tone}`} role="status">
        <Icon name={look.icon} />
        {look.label}
        {summary.readAt && <span className="text-sm font-normal text-muted">leído {when(summary.readAt)}</span>}
      </p>
      {summary.noWriteReason && (
        <p className="flex flex-wrap items-center gap-2 text-sm text-muted">
          <Tag>Solo lectura</Tag> La aplicación no escribe en este módulo. {summary.noWriteReason}
        </p>
      )}
      <Identification detail={data} />
      <section className="flex flex-col gap-3" aria-labelledby="averias-modulo">
        <h3 id="averias-modulo" className="label">
          Averías
        </h3>
        <Faults detail={data} />
        <ClearFaults address={address} hasFaults={(data.faults?.length ?? 0) > 0} />
      </section>
      {data.infoStatus === "not_requested" && summary.state !== "not_scanned" && (
        <p className="text-sm text-muted">
          Sin memoria de información: las tablas de BMW no la describen para esta variante, y no se le ha pedido.
        </p>
      )}
      {data.info && data.info.length > 0 && (
        <details className="card">
          <summary className="cursor-pointer font-medium">Memoria de información ({data.info.length})</summary>
          <p className="mt-1 text-xs text-muted">Sucesos que la centralita guarda sin considerarlos averías.</p>
          <ul className="mt-2 text-sm">
            {data.info.map((entry) => (
              <li key={entry.code} className="border-t border-line py-1">
                <span className="font-mono">{entry.codeHex}</span>{" "}
                {entry.text ? <Described of={entry.text} /> : "Código sin texto"}
                <span className="text-muted"> · {presence(entry.status)}</span>
              </li>
            ))}
          </ul>
        </details>
      )}
    </div>
  );
}
