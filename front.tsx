import Typography from '@mui/material/Typography';
import { useCallback, useContext, useEffect, useRef, useState } from 'react';
import { AppContext } from '../App';
import { UserRole } from '../Models/Jwt';
import AddIcon from '@mui/icons-material/Add';
import EditableGrid from '../Features/EditableGrid';
import { Autocomplete, Grid, IconButton, InputAdornment, TextField, Tooltip } from '@mui/material';
import ModalElement from '../Features/Modal';
import { AxiosError, AxiosResponse } from 'axios';
import { handleErros, handleSuccess } from '../Helpers/AxiosCustomHeaders';
import Button from '@mui/material/Button';
import { enqueueSnackbar } from 'notistack';
import { searchDostawcaByNameApi } from '../Services/UserService';
import { IWydanie, wydanieColumns } from '../Models/Wydanie';
import AddWydanieModal from '../SiteComponents/WydaniePage/AddWydanieModal';
import { createWydanieApi, editWydanieApi, getAllWydanieApi, removeWydanieApi } from '../Services/WydanieService';
import { OpenWydanieDetailsModal}  from '../SiteComponents/WydaniePage/OpenWydanieDetailsModal';
import { getAllTowaryApi } from '../Services/SupplyService';
import { Debounce } from '../Helpers/ButtonDebouncing';
import { AdminCheckColumn, ZwrotColumn } from '../SiteComponents/AdditionalColumns';
import SearchIcon from '@mui/icons-material/Search';
import SearchOffIcon from '@mui/icons-material/SearchOff';
import FilterListIcon from '@mui/icons-material/FilterList';
import FilterListOffIcon from '@mui/icons-material/FilterListOff';
import { ClearIcon } from '@mui/x-date-pickers';
import TimerIcon from '@mui/icons-material/Timer';
import TimerOffIcon from '@mui/icons-material/TimerOff';
import { GridRowSelectionModel } from '@mui/x-data-grid';
import { EntityType } from '../Services/MagazynService';
import { CustomDatePicker } from '../Features/DatePicker';

function WydaniePage() {
  const appContext = useContext(AppContext);
  const [rows, setRows] = useState<IWydanie[]>([]);
  const [choosenOdbiorcaId, setChoosenOdbiorcaId] = useState<number | null>(null);
  const [doubleClickedWydanieRow, setDoubleClickedWydanieRow] = useState<IWydanie | null>(null);
  const [total, setTotal] = useState<number>(0);
  const [loadingInitialization, setLoadingInitialization] = useState<boolean>(true);
  const [loadingButons, setLoadingButons] = useState<boolean>(false);
  const [page, setPage] = useState(0);
  const paginationModelChange = (param: any) => {
    appContext?.setRowsNumberPageModel(param.pageSize);
    setPage(param.page);
  };
  const [loadingCreateButton, setLoadingCreateButton] = useState<boolean>(false);
	const [value, setValue] = useState<any>(null);
  const [optionsTowary, setOptionsTowary] = useState<any[]>([]);

  const [dostawaDate, setDostawaDate] = useState<Date | null>(null);
  const [dostawcaNumber, setDostawcaNumber] = useState<string>("");
  const [orderNumber, setOrderNumber] = useState<string>("");
  const [openAddModal, setOpenAddModal] = useState(false);
  const [openDetailsModal, setOpenDetailsModal] = useState(false);
  
  const [rowSelectionModel, setRowSelectionModel] = useState<GridRowSelectionModel>([]);
  
  const [openFilters, setOpenFilters] = useState(false);
  const [orderNumberSearch, setOrderNumberSearch] = useState<string>("");
  const [dateCreatedFromValueForSearch, setDateCreatedFromValueForSearch] = useState<Date | null>(null);
  const [dateCreatedToValueForSearch, setDateCreatedToValueForSearch] = useState<Date | null>(null);
  const [dateDeliveryFromValueForSearch, setDateDeliveryFromValueForSearch] = useState<Date | null>(null);
  const [dateDeliveryToValueForSearch, setDateDeliveryToValueForSearch] = useState<Date | null>(null);
  
  const initialize = useCallback(async () => {
    if (choosenOdbiorcaId) {
      setLoadingInitialization(true);
      await getAllWydanieApi(choosenOdbiorcaId, dateCreatedFromValueForSearch, dateCreatedToValueForSearch, dateDeliveryFromValueForSearch,
        dateDeliveryToValueForSearch, orderNumberSearch, appContext!.wzOrderByNumber, appContext!.wzOrderByDostawaDate, Number(appContext?.rowsNumberPageModel), page).then(
        (response: AxiosResponse) => {
          setRows(response.data.results);
          setTotal(response.data.total);
          setLoadingInitialization(false);
        },
        (error: AxiosError) => {
          handleErros(error, appContext);
          setLoadingInitialization(false);
        });
    } else {
      setLoadingInitialization(true);
      await getAllWydanieApi(null, dateCreatedFromValueForSearch, dateCreatedToValueForSearch, dateDeliveryFromValueForSearch,
        dateDeliveryToValueForSearch, orderNumberSearch, appContext!.wzOrderByNumber, appContext!.wzOrderByDostawaDate, Number(appContext?.rowsNumberPageModel), page).then(
        (response: AxiosResponse) => {
          setRows(response.data.results);
          setTotal(response.data.total);
          setLoadingInitialization(false);
        },
        (error: AxiosError) => {
          handleErros(error, appContext);
          setLoadingInitialization(false);
        });
    }
  }, [choosenOdbiorcaId, page, appContext, orderNumberSearch, dateCreatedFromValueForSearch, dateCreatedToValueForSearch, dateDeliveryFromValueForSearch, dateDeliveryToValueForSearch]);
  useEffect(() => { initialize(); }, [initialize]);

	const getAllTowary = useCallback(async () => {
    await getAllTowaryApi(true).then(
      async (response: AxiosResponse) => {
        setOptionsTowary(response.data);
      },
      (error: AxiosError) => {
        handleErros(error, appContext);
      });
  }, [appContext]);
  useEffect(() => { getAllTowary(); }, [getAllTowary]);

  const [optionsForOdbiorcy, setOptionsForOdbiorcy] = useState([]);
  const onIdOdbiorcaRaksInputChange = (event: any, value: string, reason: any) => {
    if (value) {
      searchDostawcaByNameApi(value).then(
        (response: AxiosResponse) => {
          setOptionsForOdbiorcy(response.data);
        },
        (error: AxiosError) => {
          handleErros(error, appContext);
        });
    } else {
      setOptionsForOdbiorcy([]);
    }
  };
  
  const deleteAction = async (row: IWydanie) => {
    setLoadingInitialization(true);
    await removeWydanieApi(row.id).then(
      (response: AxiosResponse) => {
        handleSuccess(response);
        setLoadingInitialization(false);
        initialize();
      },
      (error: AxiosError) => {
        handleErros(error, appContext);
        setLoadingInitialization(false);
      }
    );
  };

  const addAction = async () => {
    if (dostawaDate === null || dostawaDate === undefined ||
    dostawcaNumber === null || dostawcaNumber === "" || dostawcaNumber === undefined ||
    orderNumber === null || orderNumber === "" || orderNumber === undefined) {
      enqueueSnackbar('Proszę uzupełnić wszystkie pola.', { variant: 'info' });
    } else {
      setLoadingCreateButton(true);
      await createWydanieApi(dostawaDate, choosenOdbiorcaId!, dostawcaNumber, orderNumber//, driverName, driverNumber, Number(euroPalletCount), Number(normalPalletCount)
        ).then(
        async (response: AxiosResponse) => {
          await Debounce(setLoadingCreateButton, false);
          initialize();
          setOpenAddModal(false);
          handleSuccess(response);
          
          setDostawaDate(null);
          setDostawcaNumber("");
          setOrderNumber("");
        },
        (error: AxiosError) => {
          handleErros(error, appContext);
          setLoadingCreateButton(false);
        }
      )
    }
  };

  const editAction = async (newRow: IWydanie, oldRow: IWydanie) : Promise<boolean> => {
    if (newRow.dostawaDate === null || newRow.dostawaDate === undefined ||
      newRow.dostawcaNumber === null || newRow.dostawcaNumber === "" || newRow.dostawcaNumber === undefined ||
      newRow.orderNumber === null || newRow.orderNumber === "" || newRow.orderNumber === undefined
    ) {
      enqueueSnackbar('Proszę uzupełnić wszystkie pola.', { variant: 'info' });
      return false;
    } else {
      return await editWydanieApi(
        newRow.id,
        newRow.dostawaDate,
        newRow.odbiorcaId,
        newRow.dostawcaNumber,
        newRow.orderNumber,
        newRow.driverName,
        newRow.driverNumber,
        newRow.euroPalletCount,
        newRow.normalPalletCount)
        .then(
          (response: AxiosResponse) => {
            initialize();
            handleSuccess(response);
            return true;
          })
        .catch(
          (error: AxiosError) => {
            handleErros(error, appContext);
            return false;
          }
        );
    }
  };
  
  const doubleClickRowAction = async (row: IWydanie) => {
    setDoubleClickedWydanieRow(row);
    setOpenDetailsModal(true);
  };

  const closeDetailsModalAction = () => {
    setOpenDetailsModal(false);
    initialize();
  };

  const ref = useRef<any>(null);

  return (
    (appContext?.userData?.userRole === UserRole.admin || appContext?.userData?.userRole === UserRole.magazynier) ?
    <><h1>Wydanie zewnętrzne</h1>
    <Grid container rowSpacing={1} alignItems={'center'} justifyContent={'center'} columnSpacing={{ xs: 1}}
      sx={{marginTop: "-10px !important", marginBottom: {xs: "10px !important", sm: "28px !important"}, textAlign: 'center'}}>
      <Grid size={{ xs: 12, sm: 6.5, md: 6, lg: 4, xl: 3.5 }}>
        <Autocomplete
					value={value}
          options={optionsForOdbiorcy}
          isOptionEqualToValue={(option: any, value: any) => option.id === value.id}
          renderOption={(props, option: any) => (
            <li {...props} key={option.id}>
              {option.label}
            </li>
          )}
          classes={{ paper: "optionsForIdDostawcaRaks" }}
          onChange={(e, data: any) => {
            if (data != null) { setValue(data); setChoosenOdbiorcaId(data.id) } else { setValue(null); setChoosenOdbiorcaId(null); }
          }}
          onInputChange={ (event: any, value: string, reason: any) => {onIdOdbiorcaRaksInputChange(event, value, reason)}}
          defaultValue={null}
          noOptionsText={'Zacznij pisac żeby zobaczyć opcje'}
          renderInput={(params) =>
            <TextField
              {...params}
              fullWidth
              variant="outlined"
              label={'Odbiorca z Raksa'}
              autoComplete="cc-number"
              />
            }
        />
      </Grid>
      <Grid size={{ xs: 2, sm: 1, md: 1, lg: 0.7, xl: 0.5 }}>
        <Button className='customAddLoadingButton'
          endIcon={<AddIcon sx={{m: '0px', fontSize: "30px !important"}}/>}
          loadingPosition="center"
          loading={loadingInitialization}
          disabled={choosenOdbiorcaId === null}
          onClick={() => setOpenAddModal(true)}>
        </Button>
      </Grid>
      <Grid size={{ xs: 2, sm: 1, md: 1, lg: 0.7, xl: 0.5 }}>
        <Button className='customAddLoadingButton'
          endIcon={openFilters ? <SearchOffIcon sx={{m: '0px', fontSize: "30px !important"}}/> : <SearchIcon sx={{m: '0px', fontSize: "30px !important"}}/>}
          loadingPosition="center"
          onClick={() => { setOpenFilters(!openFilters); setOrderNumberSearch(''); setDateCreatedFromValueForSearch(null);
            setDateCreatedToValueForSearch(null); setDateDeliveryFromValueForSearch(null); setDateDeliveryToValueForSearch(null); }}>
        </Button>
      </Grid>
      <Grid size={{ xs: 2, sm: 1, md: 1, lg: 0.7, xl: 0.5 }}>
        <Tooltip title="Sortuj malejąco po Numerze WZ" placement="top" ref={ref}>
          <span>
            <Button className='customAddLoadingButton'
              endIcon={appContext!.wzOrderByNumber ? <FilterListOffIcon sx={{m: '0px', fontSize: "30px !important"}}/> : <FilterListIcon sx={{m: '0px', fontSize: "30px !important"}}/>}
              loadingPosition="center"
              loading={loadingInitialization || loadingButons}
              onClick={() => { setLoadingButons(true); appContext!.setWzOrderByNumber(!appContext!.wzOrderByNumber); Debounce(setLoadingButons, false); }}>
            </Button>
          </span>
        </Tooltip>
      </Grid>
      <Grid size={{ xs: 2, sm: 1, md: 1, lg: 0.7, xl: 0.5 }}>
        <Tooltip title="Sortuj malejąco po Dacie Dostawy WZ" placement="top" ref={ref}>
          <span>
            <Button className='customAddLoadingButton'
              endIcon={appContext!.wzOrderByDostawaDate ? <TimerOffIcon sx={{m: '0px', fontSize: "30px !important"}}/> : <TimerIcon sx={{m: '0px', fontSize: "30px !important"}}/>}
              loadingPosition="center"
              loading={loadingInitialization || loadingButons}
              onClick={() => { setLoadingButons(true); appContext!.setWzOrderByDostawaDate(!appContext!.wzOrderByDostawaDate); Debounce(setLoadingButons, false); }}>
            </Button>
          </span>
        </Tooltip>
      </Grid>
      {openFilters && <Grid container rowSpacing={1} alignItems={'center'} justifyContent={'center'} columnSpacing={{xs: 1}}>
        <Grid size={{ xs: 12, sm: 5, md: 3, lg: 2, xl: 2 }}>
          <CustomDatePicker date={dateCreatedFromValueForSearch} filedName='Utworzony OD' setDate={setDateCreatedFromValueForSearch} variant='standard' error={false} />
        </Grid>
        <Grid size={{ xs: 12, sm: 5, md: 3, lg: 2, xl: 2 }}>
          <CustomDatePicker date={dateCreatedToValueForSearch} filedName='Utworzony DO' setDate={setDateCreatedToValueForSearch} variant='standard' error={false} />
        </Grid>
        <Grid size={{ xs: 12, sm: 5, md: 3, lg: 2, xl: 2 }}>
          <CustomDatePicker date={dateDeliveryFromValueForSearch} filedName='Data dostawy OD' setDate={setDateDeliveryFromValueForSearch} variant='standard' error={false} />
        </Grid>
        <Grid size={{ xs: 12, sm: 5, md: 3, lg: 2, xl: 2 }}>
          <CustomDatePicker date={dateDeliveryToValueForSearch} filedName='Data dostawy DO' setDate={setDateDeliveryToValueForSearch} variant='standard' error={false} />
        </Grid>
        <Grid size={{ xs: 12, sm: 10, md: 8, lg: 2, xl: 2 }}>
          <TextField
            fullWidth
            label={"Numer"}
            autoComplete="cc-number"
            onChange={(event: React.ChangeEvent<HTMLInputElement>) => {
              //setBarcodeTextFieldValue(event.target.value);
            }}
            onKeyUp={(event) => event.key === 'Enter' && setOrderNumberSearch((event.target as HTMLInputElement).value)}
            onBlur={(event) => setOrderNumberSearch(event.target.value)}
            value={orderNumberSearch}
            onInput = {(event) => {
              if ((event.target as HTMLInputElement).value !== null && (event.target as HTMLInputElement).value !== undefined) {
                (event.target as HTMLInputElement).value = (event.target as HTMLInputElement).value.replace(/[^0-9/]/g,'').toString().slice(0, 10);
                setOrderNumberSearch((event.target as HTMLInputElement).value);
              }
            }}
            InputProps={{
              endAdornment: 
                <InputAdornment position="end" style={{marginRight: '-10px', marginLeft: '0px'}}>
                  {(orderNumberSearch === '') ? <></> :
                  <IconButton onClick={(event) => {event.preventDefault(); setOrderNumberSearch('');}}>
                    <ClearIcon />
                  </IconButton>}
                </InputAdornment>
            }}
          />
        </Grid>
      </Grid>}
    </Grid>
    
    <EditableGrid
			sx={{}}
      columns={appContext?.userData?.userRole === UserRole.admin ?
        wydanieColumns.concat(ZwrotColumn(null, null, false)).concat(AdminCheckColumn(EntityType.WZ, false)) :
        wydanieColumns.concat(ZwrotColumn(null, null, false))}
      rows={rows}
      editAction={editAction}
      loading={loadingInitialization}
      setPaginationModel={paginationModelChange}
      paginationModel={{pageSize: Number(appContext?.rowsNumberPageModel), page: page}}
      total={total}
      setQueryOptions={() => null}
      doubleClickRowAction={(row: IWydanie) => doubleClickRowAction(row)}
      deleteAction={deleteAction}
      hideDeleteAction={false}
      hideEditAction={false}
      hideActionColumn={false}
      checkboxSelection={false}
      disableRowSelectionOnClick={false}
      setRowsSelectionModel={(param: any) => { setRowSelectionModel(param); }}
      rowSelectionModel={rowSelectionModel}
      hideFooter={false}
      hideFooterSelectedRowCount={false}
      columnVisibilityModel={{}}
      setColumnVisibilityModel={() => null}
      columnGroupingModel={undefined}
      additionalStyles={undefined}
      rowHeightAuto={false}
    />
    <ModalElement handleClose={() => setOpenAddModal(false)} open={openAddModal} centerCloseButton={false} additionalStyles={{width: '40% !important', minWidth: '500px !important', top: '10% !important'}}
      modalContent={
        <AddWydanieModal
          setDostawaDate={setDostawaDate}
          setDostawcaNumber={setDostawcaNumber}
          setOrderNumber={setOrderNumber}
          addAction={addAction}
          loadingCreateButton={loadingCreateButton}
          />
        }
    />
    <ModalElement handleClose={closeDetailsModalAction} open={openDetailsModal} additionalStyles={{top: '7% !important'}} centerCloseButton={false}
      modalContent={ <OpenWydanieDetailsModal doubleClickedWydanieRow={doubleClickedWydanieRow!} optionsTowary={optionsTowary} closeDetailsModalAction={closeDetailsModalAction} /> }
    />
    </> :
    <Typography sx={{ m: 2 }}>
      Nie masz uprawnień żeby zobaczyc ten widok
    </Typography>
  );
};

export default WydaniePage;
