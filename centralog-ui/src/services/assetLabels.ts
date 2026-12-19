const rooms: Record<number, string> = { 101: 'Admin Office', 202: 'Server Room', 303: 'Laboratory' }
const custodians: Record<number, string> = { 1: 'Systems Lead', 2: 'Network Admin' }

export const roomLabel = (id: number) => rooms[id] ? 'Room ' + id + ' (' + rooms[id] + ')' : 'Room #' + id
export const custodianLabel = (id: number) => 'Custodian #' + id + (custodians[id] ? ' (' + custodians[id] + ')' : '')
