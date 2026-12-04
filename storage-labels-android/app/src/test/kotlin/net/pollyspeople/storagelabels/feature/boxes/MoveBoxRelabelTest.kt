package net.pollyspeople.storagelabels.feature.boxes

import net.pollyspeople.storagelabels.core.result.ApiError
import net.pollyspeople.storagelabels.data.dto.Box
import net.pollyspeople.storagelabels.data.dto.StorageLocation
import org.junit.Assert.assertEquals
import org.junit.Assert.assertFalse
import org.junit.Assert.assertNotNull
import org.junit.Assert.assertNull
import org.junit.Assert.assertTrue
import org.junit.Test

/**
 * The relabel-on-move flow: a move into a location that already holds a box with this code
 * comes back 409, and instead of failing the screen asks for a new label and retries with it.
 */
class MoveBoxRelabelTest {

    private val box = Box(boxId = "b1", code = "A-001", name = "Winter coats", locationId = 1)
    private val garage = StorageLocation(locationId = 2, name = "Garage")
    private val clash = ApiError.Server(409, "A box with the code A-001 already exists in the destination location")

    @Test
    fun `a first clash opens the relabel prompt instead of an error`() {
        val after = BoxDetailViewModel.afterFailedMove(
            BoxDetailState(box = box), box, garage, attemptedCode = null, error = clash,
        )

        assertNull(after.error)
        val prompt = after.relabel!!
        assertEquals(garage, prompt.destination)
        assertEquals("A-001", prompt.takenCode)
        assertEquals("", prompt.newCode)
    }

    @Test
    fun `a clash on the retry keeps the prompt open with a field error`() {
        val retrying = BoxDetailState(
            box = box,
            relabel = RelabelPrompt(garage, takenCode = "A-001", newCode = "A-002", saving = true),
        )

        val after = BoxDetailViewModel.afterFailedMove(
            retrying, box, garage, attemptedCode = "A-002", error = clash,
        )

        val prompt = after.relabel!!
        assertFalse(prompt.saving)
        assertEquals("A-002", prompt.newCode)
        assertTrue(prompt.error!!.contains("A-002"))
        assertNull(after.error)
    }

    @Test
    fun `a non-clash failure on the retry stays on the prompt`() {
        val retrying = BoxDetailState(
            box = box,
            relabel = RelabelPrompt(garage, takenCode = "A-001", newCode = "A-002", saving = true),
        )

        val after = BoxDetailViewModel.afterFailedMove(
            retrying, box, garage, attemptedCode = "A-002", error = ApiError.Server(500, null),
        )

        assertFalse(after.relabel!!.saving)
        assertNotNull(after.relabel!!.error)
    }

    @Test
    fun `other first-attempt failures still surface as a screen error`() {
        val after = BoxDetailViewModel.afterFailedMove(
            BoxDetailState(box = box), box, garage, attemptedCode = null, error = ApiError.Validation("no"),
        )

        assertNull(after.relabel)
        assertEquals("You need edit access to the location you're moving this box to.", after.error)
    }

    @Test
    fun `only a 409 counts as a code clash`() {
        assertTrue(BoxDetailViewModel.isCodeClash(clash))
        assertFalse(BoxDetailViewModel.isCodeClash(ApiError.Server(500, null)))
        assertFalse(BoxDetailViewModel.isCodeClash(ApiError.Validation("no")))
    }

    @Test
    fun `the new code must be present and differ from the current one`() {
        assertNotNull(BoxDetailViewModel.validateNewCode("", "A-001"))
        assertNotNull(BoxDetailViewModel.validateNewCode("A-001", "A-001"))
        assertNull(BoxDetailViewModel.validateNewCode("A-002", "A-001"))
    }
}
