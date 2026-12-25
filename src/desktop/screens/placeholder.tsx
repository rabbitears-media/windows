import type { Params } from "../routes";

export function Placeholder({ params }: { params: Params }) {
  return <div className="page-body">{Object.values(params).join(" ")}</div>;
}
