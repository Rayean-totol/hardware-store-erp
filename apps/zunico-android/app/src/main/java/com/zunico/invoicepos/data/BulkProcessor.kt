package com.zunico.invoicepos.data

import kotlinx.coroutines.CoroutineScope
import kotlinx.coroutines.flow.MutableStateFlow
import kotlinx.coroutines.flow.StateFlow
import kotlinx.coroutines.launch

/**
 * Reads several invoices one after another in the background (app scope, so it keeps going
 * when the user leaves the screen). Each invoice is its own record; a failed one stays as a
 * Failed record with its pages for Retry AI Analysis. Products are prepared automatically.
 */
class BulkProcessor(private val repo: Repository, private val scope: CoroutineScope) {

    data class State(
        val running: Boolean = false,
        val total: Int = 0,
        val done: Int = 0,
        val failed: Int = 0,
        val created: Int = 0,
        val linked: Int = 0,
        val attention: Int = 0,
        val duplicateInvoices: Int = 0,
        val invoiceIds: List<Long> = emptyList(),
        val lastError: Throwable? = null,
        val finished: Boolean = false,
    )

    private val _state = MutableStateFlow(State())
    val state: StateFlow<State> = _state

    /** Starts reading; returns false if a run is already in progress. */
    fun start(groups: List<List<StoredPage>>): Boolean {
        if (_state.value.running || groups.isEmpty()) return false
        _state.value = State(running = true, total = groups.size)
        scope.launch {
            for (g in groups) {
                val o = try {
                    repo.analyze(g)
                } catch (e: Exception) {
                    _state.value = _state.value.let { it.copy(done = it.done + 1, failed = it.failed + 1, lastError = e) }
                    continue
                }
                _state.value = _state.value.let { s ->
                    s.copy(
                        done = s.done + 1,
                        failed = s.failed + if (o.error != null) 1 else 0,
                        created = s.created + (o.prep?.created ?: 0),
                        linked = s.linked + (o.prep?.linked ?: 0),
                        attention = s.attention + (o.prep?.attention ?: 0),
                        duplicateInvoices = s.duplicateInvoices + if (o.prep?.duplicateInvoice == true) 1 else 0,
                        invoiceIds = s.invoiceIds + o.invoiceId,
                        lastError = o.error ?: s.lastError,
                    )
                }
            }
            _state.value = _state.value.copy(running = false, finished = true)
        }
        return true
    }

    /** Retry one failed invoice of this run with its saved pages (same record). */
    fun retry(invoiceId: Long) {
        if (_state.value.running) return
        _state.value = _state.value.copy(running = true, finished = false, total = 1, done = 0, failed = 0, created = 0, linked = 0, attention = 0, duplicateInvoices = 0, invoiceIds = emptyList(), lastError = null)
        scope.launch {
            val o = repo.retryAnalysis(invoiceId)
            _state.value = _state.value.copy(
                running = false, finished = true, done = 1, failed = if (o.error != null) 1 else 0,
                created = o.prep?.created ?: 0, linked = o.prep?.linked ?: 0, attention = o.prep?.attention ?: 0,
                duplicateInvoices = if (o.prep?.duplicateInvoice == true) 1 else 0, invoiceIds = listOf(invoiceId), lastError = o.error,
            )
        }
    }

    fun dismiss() { if (!_state.value.running) _state.value = State() }
}
