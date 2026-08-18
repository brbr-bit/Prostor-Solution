export function StatCard({ label, value, note }: { label: string; value: string | number; note?: string }) {
  return <div className="stat-card"><span>{label}</span><strong>{value}</strong>{note && <small>{note}</small>}</div>
}
