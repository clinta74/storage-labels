package net.pollyspeople.storagelabels.feature.boxes

import androidx.lifecycle.SavedStateHandle
import androidx.lifecycle.ViewModel
import androidx.lifecycle.viewModelScope
import androidx.navigation.toRoute
import dagger.hilt.android.lifecycle.HiltViewModel
import kotlinx.coroutines.flow.MutableStateFlow
import kotlinx.coroutines.flow.StateFlow
import kotlinx.coroutines.flow.asStateFlow
import kotlinx.coroutines.flow.update
import kotlinx.coroutines.launch
import net.pollyspeople.storagelabels.core.inventory.BoxRepository
import net.pollyspeople.storagelabels.core.inventory.ItemRepository
import net.pollyspeople.storagelabels.core.inventory.LocationRepository
import net.pollyspeople.storagelabels.core.result.ApiError
import net.pollyspeople.storagelabels.core.result.ApiResult
import net.pollyspeople.storagelabels.core.ui.userMessage
import net.pollyspeople.storagelabels.core.user.UserRepository
import net.pollyspeople.storagelabels.data.dto.Box
import net.pollyspeople.storagelabels.data.dto.Item
import net.pollyspeople.storagelabels.data.dto.StorageLocation
import net.pollyspeople.storagelabels.navigation.Route
import javax.inject.Inject

data class BoxDetailState(
    val box: Box? = null,
    val items: List<Item> = emptyList(),
    val codeColorPattern: String = "",
    val showImages: Boolean = true,
    val canEdit: Boolean = false,
    val moveTargets: List<StorageLocation> = emptyList(),
    /** Non-null while the move dialog is asking for a new label because of a code clash. */
    val relabel: RelabelPrompt? = null,
    val loading: Boolean = true,
    val error: String? = null,
)

/**
 * A move the API refused because [destination] already has a box labeled [takenCode]. The box
 * needs a fresh label before it can go there; [newCode] is that label's code, sent with the
 * retried move so the move and the relabel land together.
 */
data class RelabelPrompt(
    val destination: StorageLocation,
    val takenCode: String,
    val newCode: String = "",
    val error: String? = null,
    val saving: Boolean = false,
)

@HiltViewModel
class BoxDetailViewModel @Inject constructor(
    savedStateHandle: SavedStateHandle,
    private val boxes: BoxRepository,
    private val items: ItemRepository,
    private val locations: LocationRepository,
    userRepository: UserRepository,
) : ViewModel() {

    private val route = savedStateHandle.toRoute<Route.BoxDetail>()

    private val _state = MutableStateFlow(BoxDetailState())
    val state: StateFlow<BoxDetailState> = _state.asStateFlow()

    init {
        viewModelScope.launch {
            userRepository.preferences.collect { preferences ->
                _state.update {
                    it.copy(
                        codeColorPattern = preferences?.codeColorPattern.orEmpty(),
                        showImages = preferences?.showImages ?: true,
                    )
                }
            }
        }
    }

    fun refresh() {
        _state.update { it.copy(loading = it.box == null, error = null) }
        viewModelScope.launch {
            val boxResult = boxes.get(route.boxId)
            if (boxResult is ApiResult.Failure) {
                _state.update { it.copy(loading = false, error = boxResult.error.userMessage()) }
                return@launch
            }

            val itemsResult = items.listByBox(route.boxId)
            val location = locations.get(route.locationId)

            _state.update {
                it.copy(
                    box = (boxResult as ApiResult.Success).value,
                    items = (itemsResult as? ApiResult.Success)?.value.orEmpty(),
                    canEdit = (location as? ApiResult.Success)?.value?.accessLevel?.canEdit ?: false,
                    loading = false,
                    error = (itemsResult as? ApiResult.Failure)?.error?.userMessage(),
                )
            }
        }
    }

    fun deleteItem(item: Item, onDone: (String) -> Unit) {
        viewModelScope.launch {
            when (val result = items.delete(item.itemId)) {
                is ApiResult.Success -> {
                    onDone("Deleted ${item.name}.")
                    refresh()
                }
                is ApiResult.Failure -> _state.update {
                    it.copy(error = result.error.userMessage())
                }
            }
        }
    }

    fun deleteBox(force: Boolean, onDone: (String) -> Unit) {
        val box = _state.value.box ?: return
        viewModelScope.launch {
            when (val result = boxes.delete(box.boxId, force)) {
                is ApiResult.Success -> onDone("Deleted ${box.name}.")
                is ApiResult.Failure -> _state.update {
                    it.copy(error = result.error.userMessage())
                }
            }
        }
    }

    /** Loads the locations this box could move to — everywhere but where it already is. */
    fun loadMoveTargets() {
        viewModelScope.launch {
            when (val result = locations.list()) {
                is ApiResult.Success -> _state.update { current ->
                    current.copy(
                        moveTargets = result.value.filter {
                            it.locationId != route.locationId && it.accessLevel.canEdit
                        },
                    )
                }
                is ApiResult.Failure -> _state.update {
                    it.copy(error = result.error.userMessage())
                }
            }
        }
    }

    fun moveBox(destination: StorageLocation, onMoved: (Long, String) -> Unit) {
        val box = _state.value.box ?: return
        viewModelScope.launch {
            when (val result = boxes.move(box.boxId, destination.locationId)) {
                is ApiResult.Success -> onMoved(destination.locationId, "Moved ${box.name}.")
                is ApiResult.Failure -> _state.update {
                    afterFailedMove(it, box, destination, attemptedCode = null, error = result.error)
                }
            }
        }
    }

    fun onRelabelCodeChange(code: String) = _state.update {
        it.copy(relabel = it.relabel?.copy(newCode = code, error = null))
    }

    /** Retries the clashing move, relabeling the box with the code from its new label. */
    fun confirmRelabel(onMoved: (Long, String) -> Unit) {
        val box = _state.value.box ?: return
        val prompt = _state.value.relabel ?: return
        if (prompt.saving) return

        val code = prompt.newCode.trim()
        validateNewCode(code, box.code)?.let { message ->
            _state.update { it.copy(relabel = prompt.copy(error = message)) }
            return
        }

        _state.update { it.copy(relabel = prompt.copy(saving = true, error = null)) }
        viewModelScope.launch {
            when (val result = boxes.move(box.boxId, prompt.destination.locationId, code)) {
                is ApiResult.Success -> {
                    _state.update { it.copy(relabel = null) }
                    onMoved(prompt.destination.locationId, "Moved ${box.name} and relabeled it $code.")
                }
                is ApiResult.Failure -> _state.update {
                    afterFailedMove(it, box, prompt.destination, attemptedCode = code, error = result.error)
                }
            }
        }
    }

    fun cancelRelabel() = _state.update { it.copy(relabel = null) }

    fun clearError() = _state.update { it.copy(error = null) }

    companion object {
        /** The API answers 409 when the destination already has a box with the code being moved in. */
        internal fun isCodeClash(error: ApiError): Boolean =
            error is ApiError.Server && error.code == 409

        /** Null when [newCode] (already trimmed) can be sent; otherwise what to show under the field. */
        internal fun validateNewCode(newCode: String, currentCode: String): String? = when {
            newCode.isEmpty() -> "Enter or scan the code on the new label."
            newCode == currentCode -> "That's the box's current code. Use the new label's code."
            else -> null
        }

        /**
         * Where a refused move leaves the screen. [attemptedCode] is null on the first attempt
         * (the box's own code) and the new label's code on a relabel retry.
         */
        internal fun afterFailedMove(
            state: BoxDetailState,
            box: Box,
            destination: StorageLocation,
            attemptedCode: String?,
            error: ApiError,
        ): BoxDetailState = when {
            // First clash: ask for a new label rather than failing the move.
            isCodeClash(error) && attemptedCode == null ->
                state.copy(relabel = RelabelPrompt(destination = destination, takenCode = box.code))

            // The new label's code is taken there too: keep the prompt open and say so on the field.
            isCodeClash(error) -> state.copy(
                relabel = state.relabel?.copy(
                    saving = false,
                    error = "${destination.name} already has a box labeled $attemptedCode too. Use a different label.",
                ),
            )

            // A relabel retry rejected for another reason: keep what was typed and show why.
            attemptedCode != null -> state.copy(
                relabel = state.relabel?.copy(saving = false, error = error.moveMessage()),
            )

            else -> state.copy(error = error.moveMessage())
        }

        // The API answers 400 when the destination isn't yours to write to.
        private fun ApiError.moveMessage(): String =
            if (this is ApiError.Validation) {
                "You need edit access to the location you're moving this box to."
            } else {
                userMessage()
            }
    }
}
