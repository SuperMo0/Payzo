/** The first thing a person reads. */
export function Welcome({ message }: { message: string }) {
  return (
    <h1 className="text-center text-3xl font-bold text-balance">{message}</h1>
  )
}
