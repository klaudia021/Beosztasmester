from datetime import date

from pydantic import BaseModel, ConfigDict, Field


class SolverInstance(BaseModel):
    model_config = ConfigDict(extra="allow")

    instanceId: str = Field(min_length=1)
    employeeIds: list[str] = Field(default_factory=list)
    startDate: date | None = None
    endDate: date | None = None
    shiftTypes: list[str] = Field(default_factory=list)


class SolveRequest(BaseModel):
    horizonId: str = Field(min_length=1)
    engineType: str = Field(min_length=1)
    instance: SolverInstance
