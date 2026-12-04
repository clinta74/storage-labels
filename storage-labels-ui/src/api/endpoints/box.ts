import { AxiosInstance } from 'axios';

export type BoxEndpoints = ReturnType<typeof getBoxEndpoints>;

export const getBoxEndpoints = (client: AxiosInstance) => ({
    getBoxes: (locationId: number) =>
        client.get<Box[]>(`box/location/${locationId}`),

    getBox: (boxId: string) =>
        client.get<Box>(`box/${boxId}`),

    createBox: (box: BoxRequest) =>
        client.post<Box>(`box`, box),

    updateBox: (boxId: string, box: Box) =>
        client.put<Box>(`box/${boxId}`, box),

    /** Moves a box; pass newCode to relabel it in the same step when its code is taken at the destination. */
    moveBox: (boxId: string, destinationLocationId: number, newCode?: string) =>
        client.put<Box>(`box/${boxId}/move`, { destinationLocationId, newCode }),

    deleteBox: (boxId: string, force?: boolean) =>
        client.delete<never>(`box/${boxId}${force ? '?force=true' : ''}`),
});