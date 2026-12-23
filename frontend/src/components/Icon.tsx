/** Iconos propios, sin marcas de terceros. Siempre van junto a un texto: son decorativos. */
const PATHS = {
  triangle: "M12 3 2 20h20L12 3Zm0 6v5m0 3v.01",
  triangleSolid: "M12 3 2 20h20L12 3Z",
  diamond: "M12 3 21 12l-9 9-9-9 9-9Z",
  info: "M12 21a9 9 0 1 0 0-18 9 9 0 0 0 0 18Zm0-10v6m0-9v.01",
  check: "M4 12.5 9.5 18 20 6.5",
  circle: "M12 21a9 9 0 1 0 0-18 9 9 0 0 0 0 18Z",
  question: "M12 21a9 9 0 1 0 0-18 9 9 0 0 0 0 18Zm-2.5-11.5a2.5 2.5 0 1 1 3.5 2.3c-.7.3-1 .9-1 1.7m0 2.9v.01",
  dash: "M5 12h14",
  dot: "M12 17a5 5 0 1 0 0-10 5 5 0 0 0 0 10Z",
  power: "M12 3v9m-5.6-6.4a8 8 0 1 0 11.2 0",
  sun: "M12 16a4 4 0 1 0 0-8 4 4 0 0 0 0 8Zm0-14v2m0 16v2M4.9 4.9l1.4 1.4m11.4 11.4 1.4 1.4M2 12h2m16 0h2M4.9 19.1l1.4-1.4M17.7 6.3l1.4-1.4",
  moon: "M20 14.5A8.5 8.5 0 0 1 9.5 4a8.5 8.5 0 1 0 10.5 10.5Z",
  refresh: "M20 11a8 8 0 0 0-14-5.3L4 8m0-5v5h5m-5 5a8 8 0 0 0 14 5.3L20 16m0 5v-5h-5",
  download: "M12 3v12m-5-5 5 5 5-5M4 21h16",
  close: "M6 6l12 12M18 6 6 18",
} as const;

export type IconName = keyof typeof PATHS;

export function Icon({ name, className = "size-4" }: { name: IconName; className?: string }) {
  const filled = name === "triangleSolid" || name === "dot";
  return (
    <svg
      viewBox="0 0 24 24"
      className={`shrink-0 ${className}`}
      fill={filled ? "currentColor" : "none"}
      stroke="currentColor"
      strokeWidth={2}
      strokeLinecap="round"
      strokeLinejoin="round"
      aria-hidden="true"
      data-icon={name}
    >
      <path d={PATHS[name]} />
    </svg>
  );
}
